using System.Text.Json;
using System.Text.Json.Serialization;

namespace CodexAccountTray;

public sealed record AppSettings(string ProjectFolder, bool AutoSwitchEnabled = false)
{
    public string RouterProfile { get; init; } = "auto";
    public string RouterEffort { get; init; } = "auto";
    public int RouterMaxSubagents { get; init; } = 2;

    // Preserve newer settings while an older tray app updates a known field.
    // They remain opaque and are not used to control this version.
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? FutureFields { get; init; }

    [JsonIgnore]
    public TaskRouterPreferences RouterPreferences =>
        new TaskRouterPreferences(RouterProfile, RouterEffort, RouterMaxSubagents).Normalize();
}

public sealed class AppSettingsStore
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        AllowDuplicateProperties = false
    };

    private readonly AppPaths _paths;
    private readonly string _settingsFile;
    private readonly object _autoSwitchGate = new();
    private int _sessionAutoSwitchDisabled;
    private int _emergencyStops;

    public AppSettingsStore(AppPaths paths)
    {
        _paths = paths;
        _settingsFile = Path.Combine(paths.Root, "settings.json");
    }

    public AppSettings Load()
    {
        if (!File.Exists(_settingsFile))
        {
            return CreateDefaultSettings();
        }

        try
        {
            AppSettings settings = JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(_settingsFile), ReadOptions)
                ?? throw new JsonException("Die Einstellungen müssen ein JSON-Objekt sein.");
            TaskRouterPreferences router = settings.RouterPreferences;
            return settings with
            {
                // Older or partial settings may omit the folder while other
                // preferences are valid and should not be reset.
                ProjectFolder = string.IsNullOrWhiteSpace(settings.ProjectFolder)
                    ? WindowsUserProfile.Desktop()
                    : settings.ProjectFolder,
                RouterProfile = router.Profile,
                RouterEffort = router.Effort,
                RouterMaxSubagents = router.MaxSubagents
            };
        }
        catch (JsonException)
        {
            PreserveCorruptSettingsFile();
            return CreateDefaultSettings();
        }
    }

    internal bool IsAutoSwitchEnabled()
    {
        if (Volatile.Read(ref _sessionAutoSwitchDisabled) != 0) return false;
        try
        {
            return Load().AutoSwitchEnabled && Volatile.Read(ref _sessionAutoSwitchDisabled) == 0;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            // Unreadable preferences must not authorize an automatic account change.
            return false;
        }
    }

    internal bool TrySetAutoSwitchEnabled(bool enabled)
    {
        lock (_autoSwitchGate)
        {
            if (_emergencyStops != 0 || !TryPersistAutoSwitch(enabled)) return false;
            Volatile.Write(ref _sessionAutoSwitchDisabled, 0);
            return true;
        }
    }

    internal async Task<bool> StopAutomaticSwitchesAsync(Func<Task> stopCurrentSwitch)
    {
        lock (_autoSwitchGate)
        {
            _emergencyStops++;
            Volatile.Write(ref _sessionAutoSwitchDisabled, 1);
        }

        bool persisted;
        try
        {
            // The monitor sees "off" immediately, even if the settings file cannot be written.
            await stopCurrentSwitch();
        }
        finally
        {
            lock (_autoSwitchGate)
            {
                try
                {
                    persisted = TryPersistAutoSwitch(false);
                }
                finally
                {
                    _emergencyStops--;
                }
            }
        }
        return persisted;
    }

    private bool TryPersistAutoSwitch(bool enabled)
    {
        try
        {
            AppSettings current = Load();
            Save(current with { AutoSwitchEnabled = enabled });
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static AppSettings CreateDefaultSettings()
    {
        return new AppSettings(WindowsUserProfile.Desktop());
    }

    private void PreserveCorruptSettingsFile()
    {
        string backupFile = $"{_settingsFile}.corrupt-{DateTime.UtcNow:yyyyMMddHHmmssfff}-{Guid.NewGuid():N}.bak";
        File.Move(_settingsFile, backupFile);
    }

    public void Save(AppSettings settings)
    {
        _paths.EnsureCreated();
        string temporary = $"{_settingsFile}.{Guid.NewGuid():N}.tmp";
        bool created = false;
        try
        {
            // Same directory for the final replace; every writer owns only its staging file.
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                created = true;
                JsonSerializer.Serialize(stream, settings);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporary, _settingsFile, overwrite: true);
            created = false;
        }
        finally
        {
            if (created)
            {
                try
                {
                    File.Delete(temporary);
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException)
                {
                    // Preserve the original failure if cleanup is blocked as well.
                }
            }
        }
    }
}
