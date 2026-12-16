using System.Collections.Frozen;
using System.Security.Cryptography;

namespace CodexAccountTray;

public sealed class LimitMonitor : IDisposable
{
    private readonly AppPaths _paths;
    private readonly AccountStore _store;
    private readonly ICodexProtocolClient _protocol;
    private readonly ICodexProcessManager _processManager;
    private readonly TimeSpan _interval;
    private readonly Func<bool> _autoSwitchEnabled;
    private readonly SemaphoreSlim _refreshGate = new(1, 1);
    private FrozenDictionary<int, AccountLimits> _current = FrozenDictionary<int, AccountLimits>.Empty;
    private readonly object _lifecycle = new();
    private readonly CancellationTokenSource _shutdown = new();
    private bool _started;
    private bool _disposed;
    private (int From, int To)? _pendingSwitch;
    private (int From, int? To)? _lastWaitNotice;

    public LimitMonitor(
        AppPaths paths,
        AccountStore store,
        ICodexProtocolClient protocol,
        ICodexProcessManager processManager,
        TimeSpan interval,
        Func<bool>? autoSwitchEnabled = null)
    {
        _paths = paths;
        _store = store;
        _protocol = protocol;
        _processManager = processManager;
        _interval = interval;
        _autoSwitchEnabled = autoSwitchEnabled ?? (() => true);
        _processManager.ProcessExited += OnProcessExited;
    }

    public IReadOnlyDictionary<int, AccountLimits> Current => Volatile.Read(ref _current);

    public event EventHandler? LimitsUpdated;

    public event EventHandler<string>? Notice;

    public void Start()
    {
        CancellationToken token;
        lock (_lifecycle)
        {
            if (_started || _disposed)
            {
                return;
            }
            _started = true;
            token = _shutdown.Token;
        }
        _ = RunAsync(token);
    }

    public async Task RefreshAsync(CancellationToken cancellationToken)
    {
        CancellationTokenSource operation;
        lock (_lifecycle)
        {
            if (_disposed)
            {
                return;
            }
            operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _shutdown.Token);
        }
        using var linkedCancellation = operation;
        cancellationToken = linkedCancellation.Token;

        if (!await _refreshGate.WaitAsync(0, cancellationToken))
        {
            return;
        }

        try
        {
            if (_processManager is ISmoothSwitchControl control)
            {
                control.SynchronizeActiveAccount();
            }
            var previousSnapshot = Current;
            var refreshed = new Dictionary<int, AccountLimits>();
            foreach (int account in _store.AccountNumbers)
            {
                if (!_store.IsLoggedIn(account))
                {
                    continue;
                }

                try
                {
                    AccountLimits latest = await ReadAccountAsync(account, cancellationToken);
                    cancellationToken.ThrowIfCancellationRequested();
                    refreshed[account] = latest;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    if (previousSnapshot.TryGetValue(account, out AccountLimits? previous))
                    {
                        refreshed[account] = previous with { IsStale = true };
                    }
                }
            }

            cancellationToken.ThrowIfCancellationRequested();
            // Readers must see a whole refresh, not individual in-flight writes.
            Volatile.Write(ref _current, refreshed.ToFrozenDictionary());
            LimitsUpdated?.Invoke(this, EventArgs.Empty);
            await ApplySwitchRuleAsync(cancellationToken);
        }
        finally
        {
            _refreshGate.Release();
        }
    }

    public void Dispose()
    {
        lock (_lifecycle)
        {
            if (_disposed)
            {
                return;
            }
            _disposed = true;
        }
        _processManager.ProcessExited -= OnProcessExited;
        _shutdown.Cancel();
        _shutdown.Dispose();

        // Refresh continuations must still release the semaphore. It uses no
        // wait handle (and therefore no unmanaged resources) in this monitor.
    }

    private async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            await RefreshAsync(cancellationToken);
            using var timer = new PeriodicTimer(_interval);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                await RefreshAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
    }

    private async Task<AccountLimits> ReadAccountAsync(int account, CancellationToken cancellationToken)
    {
        // Switches and logouts take the same lock. Without it a switch during the
        // (up to 30 s) limit read would let this method write the new account's
        // tokens into the old slot, or redeem one refresh token twice.
        using IDisposable credentials = await _store.CredentialLock.AcquireAsync(cancellationToken);
        if (_processManager.ActiveAccount == account)
        {
            AccountLimits limits = await _protocol.ReadLimitsAsync(
                _processManager.ActiveCodexHome,
                cancellationToken);
            string activeAuth = Path.Combine(_processManager.ActiveCodexHome, "auth.json");
            if (_processManager.ActiveAccount == account && File.Exists(activeAuth))
            {
                SaveRefreshedCredential(account, await File.ReadAllBytesAsync(activeAuth, cancellationToken));
            }
            return limits;
        }

        string probeHome = Path.Combine(_paths.Root, "Probe", account.ToString());
        Directory.CreateDirectory(probeHome);
        string authFile = Path.Combine(probeHome, "auth.json");
        byte[] credential = _store.Load(account);
        try
        {
            try
            {
                await File.WriteAllBytesAsync(authFile, credential, cancellationToken);
            }
            finally
            {
                CryptographicOperations.ZeroMemory(credential);
            }
            AccountLimits limits = await _protocol.ReadLimitsAsync(probeHome, cancellationToken);
            if (File.Exists(authFile))
            {
                SaveRefreshedCredential(account, await File.ReadAllBytesAsync(authFile, cancellationToken));
            }
            return limits;
        }
        finally
        {
            if (File.Exists(authFile))
            {
                File.Delete(authFile);
            }
        }
    }

    /// <summary>
    /// Writes a credential refreshed by Codex back into its slot, but only if the
    /// slot still exists and still belongs to the same account. Must be called
    /// while holding <see cref="AccountStore.CredentialLock"/>.
    /// </summary>
    internal static bool SaveRefreshedCredential(AccountStore store, int account, byte[] refreshed)
    {
        try
        {
            byte[] stored;
            try
            {
                stored = store.Load(account);
            }
            catch (Exception exception) when (exception is FileNotFoundException or DirectoryNotFoundException)
            {
                // Logged out while the limits were read: do not recreate the slot.
                return false;
            }
            try
            {
                if (AccountProfileReader.ReadAccountId(stored) != AccountProfileReader.ReadAccountId(refreshed))
                {
                    return false;
                }
            }
            finally
            {
                CryptographicOperations.ZeroMemory(stored);
            }
            store.Save(account, refreshed);
            return true;
        }
        finally
        {
            CryptographicOperations.ZeroMemory(refreshed);
        }
    }

    private void SaveRefreshedCredential(int account, byte[] refreshed) =>
        SaveRefreshedCredential(_store, account, refreshed);

    private async Task ApplySwitchRuleAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        _pendingSwitch = null;
        if (!_autoSwitchEnabled())
        {
            _lastWaitNotice = null;
            return;
        }

        var limitsSnapshot = Current;
        int? currentAccount = _processManager.ActiveAccount ?? _processManager.LastAccount;
        if (currentAccount is null ||
            !IsFreshExhausted(limitsSnapshot, currentAccount.Value))
        {
            if (_lastWaitNotice?.From != currentAccount ||
                (currentAccount is int account && limitsSnapshot.TryGetValue(account, out var limits) && !limits.IsStale))
            {
                _lastWaitNotice = null;
            }
            return;
        }

        int? next = AccountSelector.NextAvailable(
            currentAccount.Value,
            _store.AccountNumbers.Select(account => new AccountAvailability(
                account,
                _store.IsLoggedIn(account),
                FreshAvailablePercent(limitsSnapshot, account))));

        if (next is null)
        {
            if (_autoSwitchEnabled())
            {
                NotifyWaiting(currentAccount.Value, null, "Kein weiteres Konto mit ausreichenden freien Limits.");
            }
            else
            {
                _lastWaitNotice = null;
            }
            return;
        }

        bool processRunning = _processManager.IsRunning;
        // The user can turn Auto-Swap off while the candidates are being checked.
        if (!_autoSwitchEnabled())
        {
            _lastWaitNotice = null;
            return;
        }
        cancellationToken.ThrowIfCancellationRequested();

        if (processRunning)
        {
            _pendingSwitch = (currentAccount.Value, next.Value);
            NotifyWaiting(currentAccount.Value, next.Value, $"{_store.DisplayName(next.Value)} startet nach dem Ende der laufenden Antwort.");
            return;
        }

        _lastWaitNotice = null;
        try
        {
            await _processManager.StartAsync(next.Value, resumeLast: true, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception exception)
        {
            Notice?.Invoke(this,
                $"Automatischer Wechsel zu {_store.DisplayName(next.Value)} wurde nicht ausgeführt: {exception.Message}");
        }
    }

    private void NotifyWaiting(int from, int? to, string message)
    {
        var notice = (from, to);
        if (_lastWaitNotice == notice) return;
        _lastWaitNotice = notice;
        Notice?.Invoke(this, message);
    }

    private static bool IsFreshExhausted(IReadOnlyDictionary<int, AccountLimits> snapshot, int account) =>
        snapshot.TryGetValue(account, out AccountLimits? limits) && !limits.IsStale && limits.RequiresSwitch;

    private static int FreshAvailablePercent(IReadOnlyDictionary<int, AccountLimits> snapshot, int account) =>
        snapshot.TryGetValue(account, out AccountLimits? limits) && !limits.IsStale
            ? limits.AvailablePrimaryPercent
            : 0;

    private async void OnProcessExited(object? sender, EventArgs eventArgs)
    {
        CancellationToken token;
        lock (_lifecycle)
        {
            if (_disposed)
            {
                return;
            }
            token = _shutdown.Token;
        }

        // A refresh in progress will reconsider the switch using its new snapshot.
        try
        {
            if (!_refreshGate.Wait(0, token))
            {
                return;
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            return;
        }

        try
        {
            if (_pendingSwitch is not { } pending)
            {
                return;
            }

            try
            {
                token.ThrowIfCancellationRequested();
                if (_processManager.IsRunning)
                {
                    return;
                }
                _pendingSwitch = null;
                var snapshot = Current;
                int? current = _processManager.ActiveAccount ?? _processManager.LastAccount;
                if (!_autoSwitchEnabled() || current != pending.From ||
                    !_store.IsLoggedIn(pending.From) || !IsFreshExhausted(snapshot, pending.From) ||
                    !_store.IsLoggedIn(pending.To) || FreshAvailablePercent(snapshot, pending.To) <= 1)
                {
                    return;
                }

                await _processManager.StartAsync(pending.To, resumeLast: true, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
            catch (Exception exception)
            {
                Notice?.Invoke(this, $"Wechsel zu {_store.DisplayName(pending.To)} fehlgeschlagen: {exception.Message}");
            }
        }
        finally
        {
            _refreshGate.Release();
        }
    }
}
