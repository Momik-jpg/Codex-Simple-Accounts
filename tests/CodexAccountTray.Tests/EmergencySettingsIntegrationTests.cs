using System.Text.Json;
using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class EmergencySettingsIntegrationTests
{
    [Fact]
    public async Task BlockedEmergencySaveKeepsTheExistingFileAndRetriesWithoutLosingNewerFields()
    {
        if (!OperatingSystem.IsWindows()) return; // Unix allows replacing this open file.
        string root = Path.Combine(Path.GetTempPath(), $"CodexEmergencyIntegrated-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        const string json = """
            {"ProjectFolder":"C:/Fiktiv","AutoSwitchEnabled":true,
             "FutureOptions":{"Modes":["fixture",null],"Enabled":false},"FutureCount":5}
            """;
        string destination = Path.Combine(root, "settings.json");
        try
        {
            File.WriteAllText(destination, json);
            byte[] original = File.ReadAllBytes(destination);
            var store = new AppSettingsStore(new AppPaths(root));
            Assert.True(store.IsAutoSwitchEnabled());

            using (File.Open(destination, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                bool cancellationRequested = false;
                bool persisted = await store.StopAutomaticSwitchesAsync(() =>
                {
                    cancellationRequested = true;
                    Assert.False(store.IsAutoSwitchEnabled());
                    return Task.CompletedTask;
                });
                Assert.True(cancellationRequested);
                Assert.False(persisted);
                Assert.False(store.IsAutoSwitchEnabled());
                Assert.Equal(original, File.ReadAllBytes(destination));
                Assert.Empty(Directory.GetFiles(root, "settings.json.*.tmp"));
            }

            Assert.True(await store.StopAutomaticSwitchesAsync(() => Task.CompletedTask));
            Assert.False(store.Load().AutoSwitchEnabled);
            Assert.False(store.IsAutoSwitchEnabled());
            using var before = JsonDocument.Parse(json);
            using var after = JsonDocument.Parse(File.ReadAllText(destination));
            foreach (string field in new[] { "ProjectFolder", "FutureOptions", "FutureCount" })
            {
                Assert.True(JsonElement.DeepEquals(
                    before.RootElement.GetProperty(field), after.RootElement.GetProperty(field)));
            }
            Assert.Empty(Directory.GetFiles(root, "settings.json.*.tmp"));
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
