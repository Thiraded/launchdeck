using System.Text.Json;

namespace LaunchDeck.Core.System;

/// <summary>
/// Persisted user preferences for LaunchDeck v2.
/// </summary>
public sealed class AppSettings
{
    public bool CheckUpdatesOnStartup { get; set; } = true;
    public string HotkeyPreset { get; set; } = "Alt+W";
    public string? LastUpdateCheckUtc { get; set; }
    public string? GoogleDefaultTaskListId { get; set; }
    public string? GoogleDefaultTaskListTitle { get; set; }
    public int GoogleAutoSyncMinutes { get; set; } = 5;
    public bool ReminderSoundEnabled { get; set; } = true;
}

/// <summary>
/// Loads and persists <see cref="AppSettings"/> safely under %LocalAppData%\LaunchDeck\settings.json.
/// </summary>
public static class AppSettingsStore
{
    private const uint ModAlt = 0x0001;
    private const uint ModControl = 0x0002;
    private const uint ModShift = 0x0004;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    public static IReadOnlyList<string> HotkeyPresets { get; } =
    [
        "Alt+W",
        "Ctrl+Shift+L",
        "Alt+Space",
        "Ctrl+Alt+D",
        "Disabled"
    ];

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "LaunchDeck",
        "settings.json");

    public static AppSettings Load(string? path = null)
    {
        string target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        try
        {
            if (!File.Exists(target))
            {
                return new AppSettings();
            }

            string json = File.ReadAllText(target);
            AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);
            if (loaded is null)
            {
                return new AppSettings();
            }

            if (string.IsNullOrWhiteSpace(loaded.HotkeyPreset) || !HotkeyPresets.Contains(loaded.HotkeyPreset))
            {
                loaded.HotkeyPreset = "Alt+W";
            }

            if (loaded.GoogleAutoSyncMinutes < 0)
            {
                loaded.GoogleAutoSyncMinutes = 5;
            }
            else if (loaded.GoogleAutoSyncMinutes > 60)
            {
                loaded.GoogleAutoSyncMinutes = 60;
            }

            return loaded;
        }
        catch
        {
            return new AppSettings();
        }
    }

    public static void Save(AppSettings settings, string? path = null)
    {
        ArgumentNullException.ThrowIfNull(settings);
        string target = string.IsNullOrWhiteSpace(path) ? DefaultPath : path;
        string? dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(settings, JsonOptions);
        string tmp = $"{target}.{Guid.NewGuid():N}.tmp";
        File.WriteAllText(tmp, json);
        File.Move(tmp, target, overwrite: true);
    }

    public static bool TryParseHotkeyPreset(string? preset, out uint modifiers, out uint virtualKey)
    {
        switch (preset)
        {
            case "Alt+W":
                modifiers = ModAlt;
                virtualKey = 0x57; // 'W'
                return true;
            case "Ctrl+Shift+L":
                modifiers = ModControl | ModShift;
                virtualKey = 0x4C; // 'L'
                return true;
            case "Alt+Space":
                modifiers = ModAlt;
                virtualKey = 0x20; // VK_SPACE
                return true;
            case "Ctrl+Alt+D":
                modifiers = ModControl | ModAlt;
                virtualKey = 0x44; // 'D'
                return true;
            default:
                modifiers = 0;
                virtualKey = 0;
                return false;
        }
    }
}
