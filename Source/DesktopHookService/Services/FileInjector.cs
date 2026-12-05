using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace DesktopHookService.Services;

// Writes a code block from a chat answer to a file the user picked ("Inject to X:\").
public static class FileInjector
{
    public static readonly string[] Presets = { AppPaths.Root, @"X:\Roblox\", @"X:\Projects\" };

    // Code fence language -> file extension. Without a language the content is guessed.
    public static string DetectExtension(string language, string code)
    {
        switch (language.Trim().ToLowerInvariant())
        {
            case "cs" or "csharp" or "c#": return ".cs";
            case "lua" or "luau": return ".lua";
            case "json": return ".json";
            case "js" or "javascript" or "node": return ".js";
            case "ts" or "typescript": return ".ts";
            case "py" or "python": return ".py";
            case "html": return ".html";
            case "css": return ".css";
            case "xml": return ".xml";
            case "xaml": return ".xaml";
            case "java": return ".java";
            case "cpp" or "c++": return ".cpp";
            case "c": return ".c";
            case "sql": return ".sql";
            case "bat" or "cmd": return ".bat";
            case "ps1" or "powershell": return ".ps1";
            case "md" or "markdown": return ".md";
        }

        string t = code.TrimStart();
        if ((t.StartsWith('{') || t.StartsWith('[')) && IsJson(t)) return ".json";
        if (Regex.IsMatch(code, @"\busing System\b|\bnamespace \w+|\bpublic (static |partial )?class \w+")) return ".cs";
        if (Regex.IsMatch(code, @"\blocal \w+\s*=|game:GetService\(")) return ".lua";
        if (Regex.IsMatch(code, @"\brequire\(['""]|\bconst \w+\s*=|=>\s*\{")) return ".js";
        return ".txt";
    }

    public static string SuggestName(string language, string code)
    {
        var type = Regex.Match(code, @"\b(?:class|record|interface|enum)\s+([A-Z]\w*)");
        string name = type.Success ? type.Groups[1].Value : "snippet";
        return name + DetectExtension(language, code);
    }

    public static bool IsValidFileName(string name) =>
        name.Trim().Length > 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && name.Trim('.', ' ').Length > 0
        && !Regex.IsMatch(name.Trim(), @"^(con|prn|aux|nul|com\d|lpt\d)(\.|$)", RegexOptions.IgnoreCase);

    // Exactly what Write puts into the file.
    public static string Content(string code) => code.Replace("\r\n", "\n").Replace("\n", "\r\n") + "\r\n";

    public static string Write(string folder, string fileName, string code)
    {
        if (!IsValidFileName(fileName)) throw new IOException("That file name isn't allowed.");
        if (!Path.IsPathFullyQualified(folder)) throw new IOException("Pick a full folder path, such as X:\\Projects\\.");
        string drive = Path.GetPathRoot(folder) ?? "";
        if (!Directory.Exists(drive)) throw new IOException($"{drive} can't be reached. Check the drive connection.");

        Directory.CreateDirectory(folder);
        string path = Path.Combine(folder, fileName.Trim());
        File.WriteAllText(path, Content(code), new UTF8Encoding(false));
        return path;
    }

    private static bool IsJson(string text)
    {
        try { using var _ = System.Text.Json.JsonDocument.Parse(text); return true; }
        catch (System.Text.Json.JsonException) { return false; }
    }
}
