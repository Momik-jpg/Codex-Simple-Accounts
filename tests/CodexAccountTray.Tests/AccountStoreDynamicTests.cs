using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class AccountStoreDynamicTests
{
    [Fact]
    public async Task StartupAndAccountStatusSkipAnUnavailableCredentialWithoutChangingFiles()
    {
        string root = Path.Combine(Path.GetTempPath(), $"AccountStore-{Guid.NewGuid():N}");
        var paths = new AppPaths(root);
        var writer = new AccountStore(paths);
        try
        {
            writer.Save(1, Encoding.UTF8.GetBytes("fixture for the unavailable slot"));
            byte[] healthy = Encoding.UTF8.GetBytes("{\"tokens\":{\"account_id\":\"fixture-account\"}}");
            writer.Save(8, healthy);
            string active = Path.Combine(root, "active-fixture.json");
            File.WriteAllBytes(active, healthy);
            byte[] unavailableFile = File.ReadAllBytes(paths.AccountFile(1));
            byte[] healthyFile = File.ReadAllBytes(paths.AccountFile(8));

            // Inject the same exception that an unavailable Windows protection key produces.
            // Both stored inputs are ordinary files created by this test, not user credentials.
            Func<byte[], byte[]> decrypt = data => data.SequenceEqual(unavailableFile)
                ? throw new CryptographicException("Controlled protection key failure")
                : CredentialVault.Unprotect(data);
            ConstructorInfo constructor = typeof(AccountStore).GetConstructor(
                BindingFlags.Instance | BindingFlags.NonPublic, null,
                [typeof(AppPaths), typeof(Func<byte[], byte[]>)], null)!;
            var store = (AccountStore)constructor.Invoke([paths, decrypt]);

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
            Assert.Throws<CryptographicException>(() => store.Load(1));
            Assert.Equal(unavailableFile, File.ReadAllBytes(paths.AccountFile(1)));
            Assert.Equal(healthyFile, File.ReadAllBytes(paths.AccountFile(8)));
            Assert.Equal(healthy, File.ReadAllBytes(active));

            // If the user explicitly re-logs in, the next read sees the replacement.
            writer.Save(1, Encoding.UTF8.GetBytes("{\"tokens\":{\"account_id\":\"fixture-after-login\"}}"));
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
}
