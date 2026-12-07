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
    public void Save_ReplacesTheExistingCompleteSnapshot()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        try
        {
            var store = new AppSettingsStore(new AppPaths(root));
            store.Save(new AppSettings(@"C:\Before", false));
            store.Save(new AppSettings(@"C:\After", true));

            Assert.Equal(@"C:\After", store.Load().ProjectFolder);
            Assert.True(store.Load().AutoSwitchEnabled);
            Assert.Empty(Directory.GetFiles(root, "settings.json.*.tmp"));
        }
        finally
        {
            Directory.Delete(root, true);
        }
    }

    [Fact]
    public void Save_WhenAWindowsReaderBlocksReplacement_PreservesTheOldSettingsAndCanRetry()
    {
        if (!OperatingSystem.IsWindows()) return; // Unix can replace an open destination.

        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        var before = new AppSettings(@"C:\Before", false);
        var after = new AppSettings(@"C:\After", true);
        try
        {
            var store = new AppSettingsStore(new AppPaths(root));
            store.Save(before);
            string destination = Path.Combine(root, "settings.json");
            byte[] original = File.ReadAllBytes(destination);

            using (File.Open(destination, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                Exception? error = Record.Exception(() => store.Save(after));
                Assert.True(error is IOException or UnauthorizedAccessException, error?.Message);
                Assert.Equal(original, File.ReadAllBytes(destination));
                Assert.Empty(Directory.GetFiles(root, "settings.json.*.tmp"));
            }

            store.Save(after);
            Assert.Equal(after, store.Load());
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
    public void UpdatingAutoSwitchKeepsUnknownSettingsFromNewerVersions()
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string file = Path.Combine(root, "settings.json");
            const string json = """
                {"ProjectFolder":"C:/Fiktiv","AutoSwitchEnabled":true,
                 "FuturePreferences":{"Modes":["fictitious",null],"Enabled":false},
                 "FutureValue":null,"FutureNumber":123}
                """;
            File.WriteAllText(file, json);
            var store = new AppSettingsStore(new AppPaths(root));

            store.Save(store.Load() with { AutoSwitchEnabled = false });

            using var original = System.Text.Json.JsonDocument.Parse(json);
            using var updated = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            Assert.False(updated.RootElement.GetProperty("AutoSwitchEnabled").GetBoolean());
            foreach (string field in new[] { "FuturePreferences", "FutureValue", "FutureNumber" })
            {
                Assert.True(System.Text.Json.JsonElement.DeepEquals(
                    original.RootElement.GetProperty(field), updated.RootElement.GetProperty(field)));
            }
            Assert.Empty(Directory.GetFiles(root, "*.corrupt-*"));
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

    [Theory]
    [InlineData("")]
    [InlineData("\"ProjectFolder\":null,")]
    [InlineData("\"ProjectFolder\":\"  \",")]
    public void Load_MissingProjectFolderRestoresDefaultWithoutDiscardingOtherSettings(string folderField)
    {
        string root = Path.Combine(Path.GetTempPath(), $"CodexSettings-{Guid.NewGuid():N}");
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "settings.json");
            string json = "{" + folderField + "\"AutoSwitchEnabled\":true,\"FutureSetting\":123}";
            File.WriteAllText(path, json);
            var store = new AppSettingsStore(new AppPaths(root));

            AppSettings settings = store.Load();

            Assert.Equal(WindowsUserProfile.Desktop(), settings.ProjectFolder);
            Assert.True(settings.AutoSwitchEnabled);
            Assert.Equal(123, settings.FutureFields!["FutureSetting"].GetInt32());
            Assert.Equal(json, File.ReadAllText(path));
            Assert.Empty(Directory.GetFiles(root, "settings.json.corrupt-*.bak"));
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
