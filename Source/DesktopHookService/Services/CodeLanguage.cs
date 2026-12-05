namespace DesktopHookService.Services;

// The language written after ``` , or a file name / extension, normalised ("csharp", "c#" and ".cs"
// are all the same) and as a label.
public static class CodeLanguage
{
    public static string Key(string language)
    {
        string text = (language ?? "").Trim().ToLowerInvariant();
        // Fence headers can carry extras: "csharp title=Foo.cs", "js {1,3}".
        int cut = text.IndexOfAny([' ', '\t', '{', ',']);
        if (cut > 0) text = text[..cut];
        // "Foo.cs", ".cs" -> "cs"
        int dot = text.LastIndexOf('.');
        if (dot >= 0 && dot < text.Length - 1) text = text[(dot + 1)..];
        else if (text.EndsWith('.')) text = text[..^1];

        return text switch
        {
            "cs" or "csharp" or "c#" or "csx" => "cs",
            "c" or "h" or "cpp" or "cc" or "cxx" or "hpp" or "hh" or "hxx" or "c++" or "ino" => "cpp",
            "java" => "java",
            "vb" or "vbnet" or "vb.net" or "vba" or "bas" or "vbs" => "vb",
            "lua" or "luau" => "lua",
            "js" or "javascript" or "node" or "mjs" or "cjs" or "jsx" => "js",
            "ts" or "typescript" or "tsx" => "ts",
            "py" or "python" or "pyw" => "py",
            "ps1" or "powershell" or "pwsh" or "psm1" or "psd1" => "ps1",
            "bat" or "cmd" or "batch" or "dos" => "bat",
            "xml" or "xaml" or "html" or "htm" or "xhtml" or "svg" or "csproj" or "config" or "xsl" or "axml" => "xml",
            "sql" or "tsql" or "mysql" or "psql" or "pgsql" => "sql",
            "css" or "scss" or "less" => "css",
            "json" or "jsonc" => "json",
            "" or "text" or "txt" or "plain" or "plaintext" => "text",
            var other => other,
        };
    }

    public static string Label(string language) => Key(language) switch
    {
        "cs" => "C#",
        "cpp" => "C/C++",
        "java" => "Java",
        "vb" => "Visual Basic",
        "lua" => "Lua",
        "js" => "JavaScript",
        "ts" => "TypeScript",
        "py" => "Python",
        "ps1" => "PowerShell",
        "bat" => "Batch",
        "xml" => language.Trim().Length > 0 && !language.Contains('.') ? language.Trim().ToUpperInvariant() : "HTML/XML",
        "sql" => "SQL",
        "css" => "CSS",
        "json" => "JSON",
        "text" => "Code",
        _ => language.Trim(),
    };
}
