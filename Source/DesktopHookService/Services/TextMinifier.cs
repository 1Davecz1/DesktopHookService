using System.Text.RegularExpressions;

namespace DesktopHookService.Services;

// Compact relay text without altering preserved chat messages or fenced examples.
internal static class TextMinifier
{
    private static readonly Regex Fences = new(
        @"(?m)^ {0,3}(([\x60~])\2{2,})[^\n]*\n(?:[\s\S]*?^ {0,3}\1\2*[ \t]*(?=\n|$)|[\s\S]*\z)");
    private static readonly Regex DecorativeHeader = new(
        @"\A(?:[ \t]*(?://|--|#)[ \t]*[-=_*]{5,}[ \t]*(?:\r?\n|\z))+");

    public static string Minify(string text)
    {
        string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n');
        int start = 0;
        var result = new System.Text.StringBuilder(normalized.Length);
        for (Match fence = Fences.Match(normalized); fence.Success; fence = fence.NextMatch())
        {
            result.Append(Compact(normalized[start..fence.Index]));
            result.Append(fence.Value);
            start = fence.Index + fence.Length;
        }
        result.Append(Compact(normalized[start..]));
        return result.ToString().Trim('\n', '\r');
    }

    private static string Compact(string text) => Regex.Replace(
        Regex.Replace(text, @"(?m)[ \t]+$", ""), @"\n{2,}", "\n");

    public static FileAttachment Attachment(FileAttachment file)
    {
        if (file.MetadataOnly) return file;
        string suffix = System.IO.Path.GetExtension(file.Name).ToLowerInvariant();
        if (suffix is not (".cs" or ".js" or ".ts" or ".lua" or ".sql" or ".py")) return file;
        string compact = DecorativeHeader.Replace(file.Content, "");
        if (compact == file.Content) return file;
        return new FileAttachment { Name = file.Name, Content = compact, SizeBytes = file.SizeBytes, FilePath = file.FilePath };
    }

    // Rychly odhad pred odeslanim (cca 4 znaky = 1 token). Presna cisla vrati az server.
    public static int EstimateTokens(string text) => text.Length / 4;
}
