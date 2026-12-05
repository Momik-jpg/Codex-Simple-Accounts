using CodexAccountTray;

namespace CodexAccountTray.Tests;

public sealed class AppSettingsStoreTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Save_DoesNotReuseAnExistingLegacyTemporaryPath(bool legacyPathIsDirectory)
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        string legacyPath = Path.Combine(root, "settings.json.tmp");
        string marker = legacyPathIsDirectory ? Path.Combine(legacyPath, "keep.txt") : legacyPath;
        try
        {
            if (legacyPathIsDirectory) Directory.CreateDirectory(legacyPath);
            File.WriteAllText(marker, "preserve this");
            var store = new AppSettingsStore(new AppPaths(root));

            store.Save(new AppSettings(@"C:\Project", true));

            Assert.Equal("preserve this", File.ReadAllText(marker));
            Assert.Equal(@"C:\Project", store.Load().ProjectFolder);
            Assert.Empty(Directory.GetFiles(root, "settings.json.*.tmp"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Save_FailedFinalMoveRemovesOnlyTheNewStagingFile()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        string destination = Path.Combine(root, "settings.json");
        Directory.CreateDirectory(destination);
        string marker = Path.Combine(destination, "keep.txt");
        File.WriteAllText(marker, "preserve this");
        try
        {
            var store = new AppSettingsStore(new AppPaths(root));
            Assert.NotNull(Record.Exception(() => store.Save(new AppSettings(@"C:\Project"))));
            Assert.Equal("preserve this", File.ReadAllText(marker));
            Assert.Empty(Directory.GetFiles(root, "settings.json*.tmp"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Save_ExistingReadersKeepTheOldSnapshotAndNewReadersSeeTheNewOne()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        try
        {
            var store = new AppSettingsStore(new AppPaths(root));
            store.Save(new AppSettings(@"C:\Before", false));
            using var original = File.Open(Path.Combine(root, "settings.json"), FileMode.Open,
                FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(original);

            store.Save(new AppSettings(@"C:\After", true));

            var before = System.Text.Json.JsonSerializer.Deserialize<AppSettings>(reader.ReadToEnd());
            Assert.NotNull(before);
            Assert.Equal(@"C:\Before", before.ProjectFolder);
            Assert.False(before.AutoSwitchEnabled);
            Assert.Equal(@"C:\After", store.Load().ProjectFolder);
            Assert.True(store.Load().AutoSwitchEnabled);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SaveAndLoad_RestoresProjectFolder()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var store = new AppSettingsStore(new AppPaths(root));
            store.Save(new AppSettings("C:\\Projekt", true));

            Assert.Equal("C:\\Projekt", store.Load().ProjectFolder);
            Assert.True(store.Load().AutoSwitchEnabled);
            Assert.Equal("auto", store.Load().RouterProfile);
            Assert.Equal(2, store.Load().RouterMaxSubagents);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Load_OldSettings_DefaultsAutoSwitchToFalse()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "settings.json"), "{\"ProjectFolder\":\"C:\\\\Projekt\"}");

            var settings = new AppSettingsStore(new AppPaths(root)).Load();

            Assert.False(settings.AutoSwitchEnabled);
            Assert.Equal("auto", settings.RouterProfile);
            Assert.Equal("auto", settings.RouterEffort);
            Assert.Equal(2, settings.RouterMaxSubagents);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Load_NormalizesInvalidRouterPreferences()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            File.WriteAllText(Path.Combine(root, "settings.json"),
                "{\"ProjectFolder\":\"C:\\\\Projekt\",\"RouterProfile\":\"turbo\",\"RouterEffort\":\"huge\",\"RouterMaxSubagents\":9}");

            AppSettings settings = new AppSettingsStore(new AppPaths(root)).Load();

            Assert.Equal("auto", settings.RouterProfile);
            Assert.Equal("auto", settings.RouterEffort);
            Assert.Equal(2, settings.RouterMaxSubagents);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void SaveAndLoad_RestoresRouterPreferences()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            var store = new AppSettingsStore(new AppPaths(root));
            store.Save(new AppSettings("C:\\Projekt")
            {
                RouterProfile = "deep",
                RouterEffort = "xhigh",
                RouterMaxSubagents = 1
            });

            TaskRouterPreferences preferences = store.Load().RouterPreferences;

            Assert.Equal("deep", preferences.Profile);
            Assert.Equal("xhigh", preferences.Effort);
            Assert.Equal(1, preferences.MaxSubagents);
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }
}
