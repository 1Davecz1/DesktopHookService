using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace DesktopHookService.Services;

public sealed class AppSettings
{
    public List<string> FavoriteModels { get; set; } = [];
    public List<string> RecentModels { get; set; } = [];
    public bool ScreenBlackout { get; set; } = true;
    public bool TemporaryChats { get; set; }
    public string? ActiveChatId { get; set; }
    public string TitlePreset { get; set; } = "DesktopHookService";
    public string CustomTitle { get; set; } = "";
    public int BossTarget { get; set; }
    public string[] Hotkeys { get; set; } = ["Ctrl+Shift+H", "Alt+S", "Ctrl+Shift+Del", ""];
    public bool CaptureClipboard { get; set; }
    public bool AutoFallback { get; set; } = true;
    public bool PreferGeminiFallback { get; set; }
    public bool InjectKnowledge { get; set; } = true;
    public bool ClearHistory { get; set; } = true;
    public bool DeletePayloads { get; set; } = true;
    public bool CloseOnPanic { get; set; } = true;
    public bool MinimizeToTray { get; set; }
    public bool ClickThrough { get; set; }
    public int Transparency { get; set; } = 10;

    private static string Folder => Path.Combine(AppPaths.Root, "DesktopHookService");
    private static string SettingsPath => Path.Combine(AppPaths.Root, "appsettings.json");
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static JsonObject ReadSettings()
    {
        if (File.Exists(SettingsPath)) return JsonNode.Parse(File.ReadAllText(SettingsPath))?.AsObject() ?? new();
        string previous = Path.Combine(Folder, "appsettings.json");
        if (!File.Exists(previous)) return new();
        // Migrate interface preferences only. Credentials stay in private storage.
        return new JsonObject { ["Desktop"] = JsonNode.Parse(File.ReadAllText(previous))?["Desktop"]?.DeepClone() };
    }

    public static AppSettings Load()
    {
        try
        {
            if (ReadSettings()["Desktop"]?.Deserialize<AppSettings>() is { } saved)
            {
                if (saved.Hotkeys is { Length: 3 }) saved.Hotkeys = [.. saved.Hotkeys, ""];
                else if (saved.Hotkeys is not { Length: 4 }) saved.Hotkeys = new AppSettings().Hotkeys;
                if (saved.TitlePreset == "Relay Client") saved.TitlePreset = "DesktopHookService";
                return saved;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        var settings = new AppSettings();
        // Import the two files written by previous releases on first use.
        string cache = Path.Combine(Folder, "cache");
        try
        {
            string old = Path.Combine(cache, "desktop.json");
            if (File.Exists(old) && JsonNode.Parse(File.ReadAllText(old)) is JsonObject desktop)
            {
                string title = desktop["Title"]?.GetValue<string>() ?? "";
                if (title is not ("DesktopHookService" or "Relay Client")) settings.CustomTitle = title;
                settings.MinimizeToTray = desktop["MinimizeToTray"]?.GetValue<bool>() ?? false;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { }
        try
        {
            string old = Path.Combine(cache, "hotkeys.json");
            if (File.Exists(old) && JsonSerializer.Deserialize<string[]>(File.ReadAllText(old)) is { Length: 3 } keys)
                settings.Hotkeys = [.. keys, ""];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException) { }
        return settings;
    }

    public void Save()
    {
        var document = ReadSettings();
        document["Desktop"] = JsonSerializer.SerializeToNode(this, Json);
        Directory.CreateDirectory(Folder);
        string temp = SettingsPath + "." + Environment.ProcessId + ".tmp";
        try
        {
            File.WriteAllText(temp, document.ToJsonString(Json));
            File.Move(temp, SettingsPath, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
}
