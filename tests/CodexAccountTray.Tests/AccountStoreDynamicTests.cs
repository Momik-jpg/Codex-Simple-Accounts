using System.Security.Cryptography;
using System.Text;
using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class AccountStoreDynamicTests
{
    [Fact]
    public async Task StartupAndAccountStatusSkipADamagedDpapiFileWithoutChangingFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AccountStore-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        try
        {
            store.Save(1, Encoding.UTF8.GetBytes("fixture for the unavailable slot"));
            byte[] healthy = Encoding.UTF8.GetBytes("{\"tokens\":{\"account_id\":\"fixture-account\"}}");
            store.Save(8, healthy);
            string active = Path.Combine(root, "active-fixture.json");
            File.WriteAllBytes(active, healthy);
            string damagedPath = paths.AccountFile(1);
            byte[] protectedFixture = File.ReadAllBytes(damagedPath);
            byte[] unavailableFile = protectedFixture[..(protectedFixture.Length / 2)];
            File.WriteAllBytes(damagedPath, unavailableFile);
            byte[] healthyFile = File.ReadAllBytes(paths.AccountFile(8));

            // Windows DPAPI itself must reject the truncated fixture.
            Assert.Throws<CryptographicException>(() => store.Load(1));
            Assert.Equal(8, store.FindByAuthFile(active));
            File.WriteAllBytes(Path.Combine(paths.SharedCodexHome, "auth.json"), healthy);
            using var manager = new SmoothCodexProcessManager(
                store, new CodexCommand("unused-test-command", []), paths.SharedCodexHome, new UntouchedDesktop());
            Assert.Equal(8, manager.ActiveAccount);
            var switchError = await Assert.ThrowsAsync<InvalidOperationException>(() =>
                manager.StartAsync(1, resumeLast: false, CancellationToken.None));
            Assert.Contains("Konto 1", switchError.Message);
            Assert.Equal(8, manager.ActiveAccount);
            Assert.Equal(healthy, File.ReadAllBytes(Path.Combine(paths.SharedCodexHome, "auth.json")));
            Assert.Equal([1, 8], store.AccountNumbers);
            Assert.Equal(new AccountSummary("Konto 1", AccountLoginState.Unreadable), store.DescribeAccount(1));
            Assert.Equal("Konto 1", store.DisplayName(1));
            Assert.False(store.IsLoggedIn(1));
            Assert.True(store.IsLoggedIn(8));
            Assert.Equal(AccountLoginState.Missing, store.DescribeAccount(3).State);
            Assert.Equal(unavailableFile, File.ReadAllBytes(damagedPath));
            Assert.Equal(healthyFile, File.ReadAllBytes(paths.AccountFile(8)));
            Assert.Equal(healthy, File.ReadAllBytes(active));

            // If the user explicitly re-logs in, the next read sees the replacement.
            store.Save(1, Encoding.UTF8.GetBytes("{\"tokens\":{\"account_id\":\"fixture-after-login\"}}"));
            Assert.Equal(AccountLoginState.Available, store.DescribeAccount(1).State);
            Assert.True(store.IsLoggedIn(1));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class UntouchedDesktop : IProxyDesktopRuntime
    {
        public bool IsRunning => true;
        public Task CloseAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The desktop must remain open");
        public Task WaitForExitAsync(CancellationToken cancellationToken) =>
            throw new NotSupportedException("The desktop is not being replaced");
        public void Launch() => throw new NotSupportedException("No desktop launch is expected");
    }

    [Fact]
    public void ATemporarilyLockedCredentialBecomesAvailableWhenTheLockIsReleased()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AccountStore-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        try
        {
            store.Save(1, Encoding.UTF8.GetBytes("fixture"));
            using (File.Open(paths.AccountFile(1), FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Assert.Equal(AccountLoginState.Unreadable, store.DescribeAccount(1).State);
                Assert.False(store.IsLoggedIn(1));
            }
            Assert.Equal(AccountLoginState.Available, store.DescribeAccount(1).State);
            Assert.True(store.IsLoggedIn(1));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void AccountNumbers_ReturnsEveryStoredSlotInOrder()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AccountStore-{Guid.NewGuid():N}");
        var store = new AccountStore(new AppPaths(root));
        try
        {
            store.Save(7, Encoding.UTF8.GetBytes("seven"));
            store.Save(2, Encoding.UTF8.GetBytes("two"));

            Assert.Equal([2, 7], store.AccountNumbers);
            Assert.Equal(8, store.NextAccountNumber());
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Save_LeavesNoTemporaryFilesBehind()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AccountStore-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        try
        {
            store.Save(1, Encoding.UTF8.GetBytes("first"));
            store.Save(1, Encoding.UTF8.GetBytes("second"));

            Assert.Equal("second", Encoding.UTF8.GetString(store.Load(1)));
            Assert.Empty(Directory.GetFiles(paths.Accounts, "*.tmp"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void RemoveOrphanedPlaintextCredentials_DeletesCrashLeftovers()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AccountStore-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        try
        {
            store.Save(1, Encoding.UTF8.GetBytes("kept"));
            string loginHome = paths.LoginHome(3);
            Directory.CreateDirectory(loginHome);
            File.WriteAllText(Path.Combine(loginHome, "auth.json"), "synthetic");
            string probeHome = Path.Combine(root, "Probe", "1");
            Directory.CreateDirectory(probeHome);
            File.WriteAllText(Path.Combine(probeHome, "auth.json"), "synthetic");
            File.WriteAllText(Path.Combine(probeHome, "cache.json"), "kept");

            paths.RemoveOrphanedPlaintextCredentials();

            Assert.False(Directory.Exists(loginHome));
            Assert.False(File.Exists(Path.Combine(probeHome, "auth.json")));
            Assert.True(File.Exists(Path.Combine(probeHome, "cache.json")));
            Assert.Equal("kept", Encoding.UTF8.GetString(store.Load(1)));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public async Task StartAsync_WaitsForTheSharedCredentialLockBeforeTouchingCredentials()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AccountStore-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var store = new AccountStore(paths);
        try
        {
            byte[] first = Encoding.UTF8.GetBytes("{\"tokens\":{\"account_id\":\"synthetic-a\"}}");
            byte[] second = Encoding.UTF8.GetBytes("{\"tokens\":{\"account_id\":\"synthetic-b\"}}");
            store.Save(1, first);
            store.Save(2, second);
            string authFile = Path.Combine(paths.SharedCodexHome, "auth.json");
            File.WriteAllBytes(authFile, first);
            var desktop = new LaunchingDesktop();
            using var manager = new SmoothCodexProcessManager(
                store, new CodexCommand("unused-test-command", []), paths.SharedCodexHome, desktop);

            Task switching;
            using (await store.CredentialLock.AcquireAsync(CancellationToken.None))
            {
                switching = manager.StartAsync(2, resumeLast: false, CancellationToken.None);
                await Task.Delay(200);
                Assert.False(switching.IsCompleted);
                Assert.Equal(first, File.ReadAllBytes(authFile));
            }

            await switching.WaitAsync(TimeSpan.FromSeconds(10));
            Assert.Equal(2, manager.ActiveAccount);
            Assert.Equal(second, File.ReadAllBytes(authFile));
            Assert.Equal(first, store.Load(1));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    private sealed class LaunchingDesktop : IProxyDesktopRuntime
    {
        public bool IsRunning { get; private set; }
        public Task CloseAsync(CancellationToken cancellationToken)
        {
            IsRunning = false;
            return Task.CompletedTask;
        }
        public Task WaitForExitAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public void Launch() => IsRunning = true;
    }
}
