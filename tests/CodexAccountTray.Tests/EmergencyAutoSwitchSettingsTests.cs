using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class EmergencyAutoSwitchSettingsTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"CodexEmergency-{Guid.NewGuid():N}");

    [Fact]
    public async Task EmergencyStopDisablesBeforeCancellationAndBlocksReenableUntilItCompletes()
    {
        var store = new AppSettingsStore(new AppPaths(_root));
        store.Save(new AppSettings(@"C:\SyntheticProject", true));
        Assert.True(store.IsAutoSwitchEnabled());
        var cancelEntered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var finish = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<bool> operation = store.StopAutomaticSwitchesAsync(() =>
        {
            Assert.False(store.IsAutoSwitchEnabled());
            Assert.True(store.Load().AutoSwitchEnabled);
            cancelEntered.SetResult();
            return finish.Task;
        });

        await cancelEntered.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.False(store.TrySetAutoSwitchEnabled(true));
        finish.SetResult();
        Assert.True(await operation);
        Assert.False(store.Load().AutoSwitchEnabled);
        Assert.True(store.TrySetAutoSwitchEnabled(true));
        Assert.True(store.IsAutoSwitchEnabled());
    }

    [Fact]
    public async Task FailedPersistenceDoesNotPreventCancellationOrAllowAnAutomaticSwitch()
    {
        var store = new AppSettingsStore(new AppPaths(_root));
        store.Save(new AppSettings(@"C:\SyntheticProject", true));
        string destination = Path.Combine(_root, "settings.json");
        string backup = Path.Combine(_root, "settings-test-saved.json");
        File.Move(destination, backup);
        Directory.CreateDirectory(destination); // A deterministic blocked replacement on both platforms.
        bool cancelled = false;

        bool persisted = await store.StopAutomaticSwitchesAsync(() =>
        {
            cancelled = true;
            Assert.False(store.IsAutoSwitchEnabled());
            return Task.CompletedTask;
        });

        Assert.True(cancelled);
        Assert.False(persisted);
        Directory.Delete(destination);
        File.Move(backup, destination);
        Assert.True(store.Load().AutoSwitchEnabled);
        Assert.False(store.IsAutoSwitchEnabled());
        Assert.True(store.TrySetAutoSwitchEnabled(true));
        Assert.True(store.IsAutoSwitchEnabled());
    }

    [Fact]
    public async Task AFailedCancellationDoesNotResumeAutomaticSwitching()
    {
        var store = new AppSettingsStore(new AppPaths(_root));
        store.Save(new AppSettings(@"C:\SyntheticProject", true));

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            store.StopAutomaticSwitchesAsync(() => Task.FromException(new InvalidOperationException("synthetic"))));

        Assert.False(store.IsAutoSwitchEnabled());
        Assert.False(store.Load().AutoSwitchEnabled);
    }

    [Theory]
    [InlineData("AutoSwitchEnabled")]
    [InlineData(@"AutoSwitch\u0045nabled")]
    public void DuplicateSettingsNeverAuthorizeAutoSwitch(string repeatedName)
    {
        Directory.CreateDirectory(_root);
        string file = Path.Combine(_root, "settings.json");
        string json = "{\"ProjectFolder\":\"C:/Synthetic\",\"AutoSwitchEnabled\":false,\"" +
            repeatedName + "\":true}";
        File.WriteAllText(file, json);
        byte[] original = File.ReadAllBytes(file);
        var store = new AppSettingsStore(new AppPaths(_root));

        Assert.False(store.IsAutoSwitchEnabled());

        string backup = Assert.Single(Directory.GetFiles(_root, "settings.json.corrupt-*.bak"));
        Assert.Equal(original, File.ReadAllBytes(backup));
        Assert.False(store.Load().AutoSwitchEnabled);
    }

    public void Dispose()
    {
        if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
    }
}
