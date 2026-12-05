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
    private int? _pendingAccount;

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
        if (_processManager.ActiveAccount == account)
        {
            AccountLimits limits = await _protocol.ReadLimitsAsync(
                _processManager.ActiveCodexHome,
                cancellationToken);
            string activeAuth = Path.Combine(_processManager.ActiveCodexHome, "auth.json");
            if (File.Exists(activeAuth))
            {
                _store.Save(account, await File.ReadAllBytesAsync(activeAuth, cancellationToken));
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
                _store.Save(account, await File.ReadAllBytesAsync(authFile, cancellationToken));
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

    private async Task ApplySwitchRuleAsync(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (!_autoSwitchEnabled())
        {
            return;
        }

        var limitsSnapshot = Current;
        int? currentAccount = _processManager.ActiveAccount ?? _processManager.LastAccount;
        if (currentAccount is null ||
            !limitsSnapshot.TryGetValue(currentAccount.Value, out AccountLimits? currentLimits) ||
            !currentLimits.RequiresSwitch)
        {
            return;
        }

        int? next = AccountSelector.NextAvailable(
            currentAccount.Value,
            _store.AccountNumbers.Select(account => new AccountAvailability(
                account,
                _store.IsLoggedIn(account),
                limitsSnapshot.TryGetValue(account, out AccountLimits? limits)
                    ? limits.AvailablePrimaryPercent
                    : 0)));

        if (next is null)
        {
            Notice?.Invoke(this, "Kein weiteres Konto mit verfügbarem 5-Stunden- und Wochenlimit.");
            return;
        }

        if (_processManager.IsRunning)
        {
            _pendingAccount = next;
            Notice?.Invoke(this, $"{_store.DisplayName(next.Value)} startet nach dem Ende der laufenden Antwort.");
            return;
        }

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
        int? next = _pendingAccount;
        _pendingAccount = null;
        if (next is null)
        {
            return;
        }

        try
        {
            token.ThrowIfCancellationRequested();
            await _processManager.StartAsync(next.Value, resumeLast: true, token);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            Notice?.Invoke(this, $"Wechsel zu {_store.DisplayName(next.Value)} fehlgeschlagen: {exception.Message}");
        }
    }
}
