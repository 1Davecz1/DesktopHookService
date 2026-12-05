using System.IO;
using System.Text.Json;

namespace DesktopHookService.Services;

internal sealed class ProjectWorkspace
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
    public string Model { get; set; } = "claude";
    public string? ModelTag { get; set; }
    public string? Effort { get; set; }
    public int MaxTokens { get; set; } = 300;
    public List<string> Pins { get; set; } = [];

    public override string ToString() => Name;
}

internal static class ProjectStore
{
    private static string FilePath => Path.Combine(AppPaths.Root, "DesktopHookService", "projects.json");

    public static List<ProjectWorkspace> Load()
    {
        if (!File.Exists(FilePath)) return [];
        return JsonSerializer.Deserialize<List<ProjectWorkspace>>(File.ReadAllText(FilePath)) ?? [];
    }

    public static void Save(IEnumerable<ProjectWorkspace> projects)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temp, JsonSerializer.Serialize(projects, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    public static bool IsInside(string root, string path)
    {
        string relative = Path.GetRelativePath(root, path);
        return relative != "." && relative != ".." && !Path.IsPathRooted(relative) &&
            !relative.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal);
    }
}
