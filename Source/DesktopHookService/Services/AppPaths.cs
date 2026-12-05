using System.IO;
using System.Text.Json;

namespace DesktopHookService.Services;

// Where everything lives. Layout under X:\DesktopHookService:
//   <root>\Data\in, Data\out, Data\heartbeat.json, Data\usage.json   (shared with HomeServer)
//   <root>\DesktopHookService\saved_chats\                                  (saved conversations)
//   <root>\DesktopHookService\bin\DesktopHookService.exe                          (published app)
// settings.json next to the .exe can set WorkspaceRoot and DataDir for a local installation.
public static class AppPaths
{
    public static string Root { get; }
    public static string DataDir { get; }
    public static string? Notice { get; }   // set when a fallback folder is in use
    public static string InDir => Path.Combine(DataDir, "in");
    public static string OutDir => Path.Combine(DataDir, "out");
    public static string HeartbeatFile => Path.Combine(DataDir, "heartbeat.json");
    public static string UsageFile => Path.Combine(DataDir, "usage.json");
    public static string SavedChatsDir { get; }
    // Private to this PC and user (never on the shared drive): the encryption key and picture originals.
    public static string LocalDir => Environment.GetEnvironmentVariable("RELAY_LOCAL_DIR") is { Length: > 0 } dir
        ? dir : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesktopHookService");
    public static string HistoryFile => Path.Combine(LocalDir, "cache", "history.enc");

    static AppPaths()
    {
        string exeDir = AppContext.BaseDirectory;
        Root = ReadConfiguredDirectory(exeDir, "WorkspaceRoot") ?? FindRoot(exeDir);
        string? overrideDir = Environment.GetEnvironmentVariable("DATA_DIR");
        if (string.IsNullOrWhiteSpace(overrideDir)) overrideDir = Environment.GetEnvironmentVariable("CODEX_RELAY_DATA");
        string defaultData = Root.Equals(@"X:\DesktopHookService", StringComparison.OrdinalIgnoreCase)
            ? @"X:\Data" : Path.Combine(Root, "Data");
        DataDir = !string.IsNullOrWhiteSpace(overrideDir) ? Path.GetFullPath(overrideDir)
            : ReadConfiguredDirectory(exeDir, "DataDir") ?? defaultData;
        SavedChatsDir = Path.Combine(LocalDir, "saved_chats");
    }

    // Walk up from the .exe until we find the folder that holds DesktopHookService next to Data or HomeServer.
    private static string FindRoot(string start)
    {
        var dir = new DirectoryInfo(start);
        if (dir.Name.Equals("DesktopHookClient", StringComparison.OrdinalIgnoreCase))
            return LocalDir;
        while (dir != null)
        {
            bool hasClient = Directory.Exists(Path.Combine(dir.FullName, "DesktopHookService"));
            bool hasData = Directory.Exists(Path.Combine(dir.FullName, "Data")) || Directory.Exists(Path.Combine(dir.FullName, "HomeServer"));
            if (hasClient && hasData) return dir.FullName;
            dir = dir.Parent;
        }
        // Fallback for DesktopHookService\bin\DesktopHookService.exe: two folders up.
        return Path.GetFullPath(Path.Combine(start, "..", ".."));
    }

    private static string? ReadConfiguredDirectory(string exeDir, string propertyName)
    {
        try
        {
            string file = Path.Combine(exeDir, "settings.json");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            if (doc.RootElement.TryGetProperty(propertyName, out var value) && value.GetString() is { Length: > 0 } path)
                return Path.GetFullPath(path, exeDir);
        }
        catch (Exception)
        {
            // A broken settings.json falls back to the default layout.
        }
        return null;
    }
}
