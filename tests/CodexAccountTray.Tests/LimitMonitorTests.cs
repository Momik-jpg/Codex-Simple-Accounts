using System.Text;
using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class LimitMonitorTests
{
    [Fact]
    public async Task RefreshAsync_SwitchesToNextAvailableAccountAtOnePercent()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("account-1"));
        store.Save(2, Encoding.UTF8.GetBytes("account-2"));
        var protocol = new FakeProtocolClient(new Dictionary<int, int> { [1] = 1, [2] = 80 });
        var process = new FakeProcessManager { LastAccount = 1 };
        var monitor = new LimitMonitor(paths, store, protocol, process, TimeSpan.FromMinutes(9), () => true);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);

            Assert.Equal(2, process.StartedAccount);
            Assert.True(process.ResumedLast);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RefreshAsync_DoesNotSwitchWhenAutoSwapIsOff()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("account-1"));
        store.Save(2, Encoding.UTF8.GetBytes("account-2"));
        var protocol = new FakeProtocolClient(new Dictionary<int, int> { [1] = 1, [2] = 80 });
        var process = new FakeProcessManager { LastAccount = 1 };
        var monitor = new LimitMonitor(paths, store, protocol, process, TimeSpan.FromMinutes(9), () => false);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Null(process.StartedAccount);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshAsync_DoesNotStartOrQueueIfDisabledDuringEligibilityChecks(bool running)
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("synthetic-one"));
        store.Save(2, Encoding.UTF8.GetBytes("synthetic-two"));
        var protocol = new FakeProtocolClient(new Dictionary<int, int> { [1] = 1, [2] = 80 });
        var process = new FakeProcessManager { LastAccount = 1, IsRunning = running };
        int checks = 0;
        bool enabledAgain = false;
        using var monitor = new LimitMonitor(paths, store, protocol, process,
            TimeSpan.FromMinutes(9), () => enabledAgain || checks++ == 0);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Equal(2, checks);
            Assert.Null(process.StartedAccount);

            // Re-enabling later must not revive a decision made while Auto-Swap was disabled.
            enabledAgain = true;
            process.IsRunning = false;
            process.RaiseProcessExited();
            Assert.Null(process.StartedAccount);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RefreshAsync_OnlyAnnouncesTheSameWaitOnceUntilLimitsRecover(bool hasNextAccount)
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("synthetic-one"));
        store.Save(2, Encoding.UTF8.GetBytes("synthetic-two"));
        var remaining = new Dictionary<int, int> { [1] = 1, [2] = hasNextAccount ? 80 : 0 };
        var process = new FakeProcessManager { LastAccount = 1, IsRunning = true };
        using var monitor = new LimitMonitor(paths, store, new FakeProtocolClient(remaining),
            process, TimeSpan.FromMinutes(9), () => true);
        var notices = new List<string>();
        monitor.Notice += (_, message) => notices.Add(message);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Single(notices);

            remaining.Remove(1);
            await monitor.RefreshAsync(CancellationToken.None); // A temporary failed read is not a new episode.
            remaining[1] = 1;
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Single(notices);

            remaining[1] = 40;
            await monitor.RefreshAsync(CancellationToken.None);
            remaining[1] = 1;
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Equal(2, notices.Count);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RefreshAsync_SwitchesWhenWeeklyLimitIsEmpty()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("account-1"));
        store.Save(2, Encoding.UTF8.GetBytes("account-2"));
        var protocol = new FakeProtocolClient(
            new Dictionary<int, int> { [1] = 80, [2] = 80 },
            new Dictionary<int, int> { [1] = 0, [2] = 80 });
        var process = new FakeProcessManager { LastAccount = 1 };
        var monitor = new LimitMonitor(paths, store, protocol, process, TimeSpan.FromMinutes(9), () => true);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);

            Assert.Equal(2, process.StartedAccount);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RefreshAsync_SkipsAccountWithEmptyWeeklyLimit()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("account-1"));
        store.Save(2, Encoding.UTF8.GetBytes("account-2"));
        store.Save(3, Encoding.UTF8.GetBytes("account-3"));
        var protocol = new FakeProtocolClient(
            new Dictionary<int, int> { [1] = 80, [2] = 80, [3] = 70 },
            new Dictionary<int, int> { [1] = 0, [2] = 0, [3] = 50 });
        var process = new FakeProcessManager { LastAccount = 1 };
        var monitor = new LimitMonitor(paths, store, protocol, process, TimeSpan.FromMinutes(9), () => true);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);

            Assert.Equal(3, process.StartedAccount);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task RefreshAsync_DoesNotSwitchBasedOnStaleLimits(int failedAccount)
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("synthetic-one"));
        store.Save(2, Encoding.UTF8.GetBytes("synthetic-two"));
        var remaining = new Dictionary<int, int> { [1] = failedAccount == 1 ? 1 : 40, [2] = 80 };
        var process = new FakeProcessManager { LastAccount = 1 };
        bool enabled = false;
        using var monitor = new LimitMonitor(paths, store, new FakeProtocolClient(remaining), process,
            TimeSpan.FromMinutes(9), () => enabled);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);
            remaining[1] = 1;
            remaining.Remove(failedAccount);
            enabled = true;

            await monitor.RefreshAsync(CancellationToken.None);

            Assert.True(monitor.Current[failedAccount].IsStale);
            Assert.Null(process.StartedAccount);

            remaining[failedAccount] = failedAccount == 1 ? 1 : 80;
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Equal(2, process.StartedAccount);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData("unchanged", 2)]
    [InlineData("disabled", null)]
    [InlineData("stale", null)]
    [InlineData("different account", null)]
    public async Task ProcessExit_RevalidatesTheQueuedSwitch(string change, int? target)
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("synthetic-one"));
        store.Save(2, Encoding.UTF8.GetBytes("synthetic-two"));
        var remaining = new Dictionary<int, int> { [1] = 1, [2] = 80 };
        var process = new FakeProcessManager { LastAccount = 1, IsRunning = true };
        bool enabled = true;
        using var monitor = new LimitMonitor(paths, store, new FakeProtocolClient(remaining), process,
            TimeSpan.FromMinutes(9), () => enabled);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Null(process.StartedAccount);

            if (change == "disabled")
            {
                enabled = false;
            }
            else if (change == "stale")
            {
                remaining.Remove(2);
                await monitor.RefreshAsync(CancellationToken.None);
                Assert.True(monitor.Current[2].IsStale);
            }
            else if (change == "different account")
            {
                process.LastAccount = 2;
            }

            process.IsRunning = false;
            process.RaiseProcessExited();

            Assert.Equal(target, process.StartedAccount);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RefreshAsync_KeepsProbeCacheButRemovesPlaintextCredential()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("account-1"));
        var protocol = new FakeProtocolClient(new Dictionary<int, int> { [1] = 80 });
        var process = new FakeProcessManager { LastAccount = 1 };
        var monitor = new LimitMonitor(paths, store, protocol, process, TimeSpan.FromMinutes(9), () => false);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);

            string probeHome = Path.Combine(root, "Probe", "1");
            Assert.True(Directory.Exists(probeHome));
            Assert.False(File.Exists(Path.Combine(probeHome, "auth.json")));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RefreshAsync_ReportsRejectedAutomaticSwitchWithoutFailingRefresh()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("account-1"));
        store.Save(2, Encoding.UTF8.GetBytes("account-2"));
        var protocol = new FakeProtocolClient(new Dictionary<int, int> { [1] = 1, [2] = 80 });
        var process = new FakeProcessManager
        {
            LastAccount = 1,
            StartException = new InvalidOperationException("Während einer Auto-Aufgabe gesperrt.")
        };
        var monitor = new LimitMonitor(paths, store, protocol, process, TimeSpan.FromMinutes(9), () => true);
        string? notice = null;
        monitor.Notice += (_, message) => notice = message;

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);

            Assert.Null(process.StartedAccount);
            Assert.Contains("nicht ausgeführt", notice);
            Assert.Contains("Auto-Aufgabe", notice);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task Dispose_CancelsInFlightRefreshWithoutDisposingItsSemaphore()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("synthetic-account"));
        var protocol = new BlockingProtocolClient();
        var process = new FakeProcessManager { LastAccount = 1 };
        using var monitor = new LimitMonitor(paths, store, protocol, process, TimeSpan.FromMinutes(9), () => false);

        try
        {
            int updates = 0;
            monitor.LimitsUpdated += (_, _) => updates++;
            Task refresh = monitor.RefreshAsync(CancellationToken.None);
            await protocol.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
            monitor.Dispose();
            protocol.Release.TrySetResult();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh.WaitAsync(TimeSpan.FromSeconds(5)));
            await monitor.RefreshAsync(CancellationToken.None);
            Assert.Equal(0, updates);
            Assert.False(File.Exists(Path.Combine(root, "Probe", "1", "auth.json")));
            Assert.Null(process.StartedAccount);
        }
        finally
        {
            protocol.Release.TrySetResult();
            Directory.Delete(root, true);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Refresh_PublishesOnlyACompleteSnapshot(bool cancel)
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, Encoding.UTF8.GetBytes("synthetic-one"));
        store.Save(2, Encoding.UTF8.GetBytes("synthetic-two"));
        var protocol = new SnapshotProtocolClient();
        using var monitor = new LimitMonitor(paths, store, protocol, new FakeProcessManager(),
            TimeSpan.FromMinutes(9), () => false);
        using var cancellation = new CancellationTokenSource();
        Task? inFlight = null;

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);
            var first = monitor.Current;
            Assert.Equal(10, first[1].Primary!.UsedPercent);
            Assert.Equal(20, first[2].Primary!.UsedPercent);

            protocol.BlockSecond = true;
            inFlight = monitor.RefreshAsync(cancellation.Token);
            await protocol.Entered.Task.WaitAsync(TimeSpan.FromSeconds(5));

            Assert.Same(first, monitor.Current);
            Assert.Equal(10, first[1].Primary!.UsedPercent);
            Assert.Equal(20, first[2].Primary!.UsedPercent);

            if (cancel)
            {
                cancellation.Cancel();
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() => inFlight.WaitAsync(TimeSpan.FromSeconds(5)));
                Assert.Same(first, monitor.Current);
            }
            else
            {
                protocol.Release.TrySetResult();
                await inFlight.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.NotSame(first, monitor.Current);
                Assert.Equal(40, monitor.Current[1].Primary!.UsedPercent);
                Assert.Equal(50, monitor.Current[2].Primary!.UsedPercent);
            }

            Assert.Equal(10, first[1].Primary!.UsedPercent);
            Assert.Equal(20, first[2].Primary!.UsedPercent);
        }
        finally
        {
            protocol.Release.TrySetResult();
            if (inFlight is not null)
            {
                try { await inFlight.WaitAsync(TimeSpan.FromSeconds(5)); }
                catch (OperationCanceledException) { }
            }
            Directory.Delete(root, true);
        }
    }

    private static byte[] AuthFor(string accountId, string marker) =>
        Encoding.UTF8.GetBytes($"{{\"tokens\":{{\"account_id\":\"{accountId}\",\"marker\":\"{marker}\"}}}}");

    [Fact]
    public async Task RefreshAsync_DoesNotSaveActiveTokensOfAnotherAccountIntoTheSlot()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        byte[] original = AuthFor("synthetic-a", "stored");
        store.Save(1, original);
        // Simulates a switch that already replaced the active auth.json with account B.
        string activeHome = Path.Combine(root, "active", "1");
        Directory.CreateDirectory(activeHome);
        File.WriteAllBytes(Path.Combine(activeHome, "auth.json"), AuthFor("synthetic-b", "switched"));
        var process = new FakeProcessManager { ActiveAccount = 1, LastAccount = 1, ActiveCodexHome = activeHome };
        using var monitor = new LimitMonitor(paths, store, new FakeProtocolClient(new Dictionary<int, int> { [1] = 80 }),
            process, TimeSpan.FromMinutes(9), () => false);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);

            Assert.Equal(AuthFor("synthetic-a", "stored"), store.Load(1));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RefreshAsync_SavesRefreshedActiveTokensOfTheSameAccount()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, AuthFor("synthetic-a", "stored"));
        string activeHome = Path.Combine(root, "active", "1");
        Directory.CreateDirectory(activeHome);
        File.WriteAllBytes(Path.Combine(activeHome, "auth.json"), AuthFor("synthetic-a", "refreshed"));
        var process = new FakeProcessManager { ActiveAccount = 1, LastAccount = 1, ActiveCodexHome = activeHome };
        using var monitor = new LimitMonitor(paths, store, new FakeProtocolClient(new Dictionary<int, int> { [1] = 80 }),
            process, TimeSpan.FromMinutes(9), () => false);

        try
        {
            await monitor.RefreshAsync(CancellationToken.None);

            Assert.Equal(AuthFor("synthetic-a", "refreshed"), store.Load(1));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SaveRefreshedCredential_DoesNotRecreateARemovedSlot()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var store = new AccountStore(new AppPaths(root));
        try
        {
            store.Save(1, AuthFor("synthetic-a", "stored"));
            store.Remove(1);

            Assert.False(LimitMonitor.SaveRefreshedCredential(store, 1, AuthFor("synthetic-a", "refreshed")));
            Assert.Empty(store.AccountNumbers);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SaveRefreshedCredential_RejectsAMismatchedAccountId()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var store = new AccountStore(new AppPaths(root));
        try
        {
            store.Save(1, AuthFor("synthetic-a", "stored"));

            Assert.False(LimitMonitor.SaveRefreshedCredential(store, 1, AuthFor("synthetic-b", "other")));
            Assert.Equal(AuthFor("synthetic-a", "stored"), store.Load(1));
            Assert.True(LimitMonitor.SaveRefreshedCredential(store, 1, AuthFor("synthetic-a", "refreshed")));
            Assert.Equal(AuthFor("synthetic-a", "refreshed"), store.Load(1));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task RefreshAsync_WaitsForTheSharedCredentialLock()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexMonitor-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        store.Save(1, AuthFor("synthetic-a", "stored"));
        var protocol = new BlockingProtocolClient();
        protocol.Release.TrySetResult();
        using var monitor = new LimitMonitor(paths, store, protocol, new FakeProcessManager { LastAccount = 1 },
            TimeSpan.FromMinutes(9), () => false);

        try
        {
            Task refresh;
            using (await store.CredentialLock.AcquireAsync(CancellationToken.None))
            {
                refresh = monitor.RefreshAsync(CancellationToken.None);
                await Task.Delay(200);
                Assert.False(protocol.Entered.Task.IsCompleted);
                Assert.False(File.Exists(Path.Combine(root, "Probe", "1", "auth.json")));
            }

            await refresh.WaitAsync(TimeSpan.FromSeconds(5));
            Assert.True(protocol.Entered.Task.IsCompleted);
            Assert.False(store.CredentialLock.IsHeld);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class SnapshotProtocolClient : ICodexProtocolClient
    {
        public bool BlockSecond { get; set; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<AccountLimits> ReadLimitsAsync(string codexHome, CancellationToken cancellationToken)
        {
            int account = int.Parse(Path.GetFileName(codexHome));
            if (BlockSecond && account == 2)
            {
                Entered.TrySetResult();
                await Release.Task.WaitAsync(cancellationToken);
            }

            int used = (BlockSecond ? 30 : 0) + 10 * account;
            return new AccountLimits(new RateLimitWindow(used, null, 300), null, DateTimeOffset.UtcNow);
        }
    }

    private sealed class BlockingProtocolClient : ICodexProtocolClient
    {
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<AccountLimits> ReadLimitsAsync(string codexHome, CancellationToken cancellationToken)
        {
            Entered.TrySetResult();
            await Release.Task.WaitAsync(cancellationToken);
            return new AccountLimits(null, null, DateTimeOffset.UtcNow);
        }
    }

    private sealed class FakeProtocolClient(
        IReadOnlyDictionary<int, int> primaryRemaining,
        IReadOnlyDictionary<int, int>? secondaryRemaining = null) : ICodexProtocolClient
    {
        public Task<AccountLimits> ReadLimitsAsync(string codexHome, CancellationToken cancellationToken)
        {
            int account = int.Parse(Path.GetFileName(codexHome));
            int primaryUsed = 100 - primaryRemaining[account];
            int secondaryUsed = 100 - (secondaryRemaining?.GetValueOrDefault(account) ?? 80);
            return Task.FromResult(new AccountLimits(
                new RateLimitWindow(primaryUsed, null, 300),
                new RateLimitWindow(secondaryUsed, null, 10080),
                DateTimeOffset.Now));
        }
    }

    private sealed class FakeProcessManager : ICodexProcessManager
    {
        public bool IsRunning { get; set; }
        public int? ActiveAccount { get; set; }
        public int? PendingAccount => null;
        public int? LastAccount { get; set; }
        public string ActiveCodexHome { get; set; } = string.Empty;
        public int? StartedAccount { get; private set; }
        public bool ResumedLast { get; private set; }
        public Exception? StartException { get; set; }
        public event EventHandler? ProcessExited;

        public void RaiseProcessExited() => ProcessExited?.Invoke(this, EventArgs.Empty);

        public Task StartAsync(int accountNumber, bool resumeLast, CancellationToken cancellationToken)
        {
            if (StartException is not null)
            {
                return Task.FromException(StartException);
            }
            StartedAccount = accountNumber;
            ResumedLast = resumeLast;
            LastAccount = accountNumber;
            return Task.CompletedTask;
        }
    }
}
