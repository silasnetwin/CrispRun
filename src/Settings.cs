using System.Text.Json;
using System.Text.Json.Serialization;

namespace CrispRun;

internal sealed class AppSettings
{
    public string Hotkey { get; set; } = "Ctrl+Space";
    public bool SuppressHotkeyInFullscreen { get; set; } = true;
    public string ThemeMode { get; set; } = "Dark";
    public bool Autostart { get; set; } = true;
    public bool PlayLaunchSound { get; set; } = true;
    public string SearchEnginePrefix { get; set; } = "g";
    public string YouTubePrefix { get; set; } = "yt";
    public string GitHubPrefix { get; set; } = "gh";
    public Dictionary<string, int> LaunchCounts { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public static string AppDir
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrispRun");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    public static string SettingsPath => Path.Combine(AppDir, "settings.json");
    public static string RatesPath => Path.Combine(AppDir, "rates.json");

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var settings = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                // Migrate old default that conflicts with Windows system menu
                if (string.Equals(settings.Hotkey, "Alt+Space", StringComparison.OrdinalIgnoreCase))
                {
                    settings.Hotkey = "Ctrl+Space";
                    settings.Save();
                }
                return settings;
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppDir);
            File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, JsonOptions));
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    public void RecordLaunch(string key)
    {
        if (string.IsNullOrWhiteSpace(key)) return;
        LaunchCounts[key] = LaunchCounts.GetValueOrDefault(key) + 1;

        // Keep the file small and avoid unbounded growth.
        const int maxEntries = 300;
        if (LaunchCounts.Count > maxEntries)
        {
            var trimmed = LaunchCounts
                .OrderByDescending(kv => kv.Value)
                .ThenBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
                .Take(maxEntries)
                .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);
            LaunchCounts = trimmed;
        }

        Save();
    }
}

