using System.Text.Json;
using System.Text.Json.Serialization;
using GameModeTool.Core.Models;

namespace GameModeTool.Core.Services;

public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() }
    };

    private readonly string _settingsPath;

    public SettingsStore(string? baseDirectory = null)
    {
        var dir = string.IsNullOrWhiteSpace(baseDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameModeTool")
            : baseDirectory;

        Directory.CreateDirectory(dir);
        _settingsPath = Path.Combine(dir, "settings.json");
    }

    public string SettingsPath => _settingsPath;

    public AppSettings Load()
    {
        if (!File.Exists(_settingsPath))
        {
            var defaults = DefaultRulesProvider.CreateDefaultSettings();
            Save(defaults);
            return defaults;
        }

        try
        {
            var json = File.ReadAllText(_settingsPath);
            var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded is null)
                return DefaultRulesProvider.CreateDefaultSettings();

            EnsureDefaultsPopulated(loaded);
            return loaded;
        }
        catch
        {
            return DefaultRulesProvider.CreateDefaultSettings();
        }
    }

    public void Save(AppSettings settings)
    {
        var directory = Path.GetDirectoryName(_settingsPath);
        if (!string.IsNullOrWhiteSpace(directory))
            Directory.CreateDirectory(directory);

        var tempPath = _settingsPath + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _settingsPath, overwrite: true);
    }

    private static void EnsureDefaultsPopulated(AppSettings settings)
    {
        if (settings.AiRules.Count == 0)
            settings.AiRules = DefaultRulesProvider.CreateDefaultRules();

        if (settings.Hotkeys.Count == 0)
        {
            settings.Hotkeys = DefaultRulesProvider.CreateDefaultHotkeys();
        }
        else
        {
            foreach (var def in DefaultRulesProvider.CreateDefaultHotkeys())
            {
                if (!settings.Hotkeys.Any(h => h.Action == def.Action))
                    settings.Hotkeys.Add(def);
            }
        }

        if (string.IsNullOrWhiteSpace(settings.Capture.ScreenshotsDirectory))
        {
            settings.Capture.ScreenshotsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "GameModeHUD", "Screenshots");
        }

        if (string.IsNullOrWhiteSpace(settings.Capture.RecordingsDirectory))
        {
            settings.Capture.RecordingsDirectory = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "GameModeHUD", "Recordings");
        }
    }
}
