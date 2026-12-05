using System.Globalization;
using System.IO;
using System.Text;

namespace DesktopHookService.Services;

// Decides what a dropped or picked file is, and reads text/code files.
public static class AttachmentReader
{
    private const int MaxTextBytes = 200 * 1024;

    public static readonly string[] TextExtensions =
        { ".sql", ".txt", ".json", ".cs", ".lua", ".md", ".js", ".ts", ".py", ".xaml", ".xml", ".html", ".css", ".csv", ".log", ".yaml", ".yml" };
    public static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".webp", ".bmp", ".gif" };
    private static readonly string[] BinaryExtensions = [".zip", ".exe", ".dll"];

    public static bool IsText(string path) => TextExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());
    public static bool IsImage(string path) => ImageExtensions.Contains(Path.GetExtension(path).ToLowerInvariant());

    public static FileAttachment ReadFile(string path)
    {
        var info = new FileInfo(path);
        long size = info.Length;
        if (IsText(path)) return ReadText(path);
        if (!BinaryExtensions.Contains(info.Extension, StringComparer.OrdinalIgnoreCase) && size <= MaxTextBytes)
        {
            byte[] bytes = FileRetry.Run(() => File.ReadAllBytes(path));
            try
            {
                using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, true), true);
                string text = reader.ReadToEnd();
                if (!text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
                    return new FileAttachment { Name = info.Name, Content = text, SizeBytes = size };
            }
            catch (DecoderFallbackException) { }
        }
        return new FileAttachment { Name = info.Name, FilePath = info.FullName, MetadataOnly = true, SizeBytes = size };
    }

    public static FileAttachment ReadText(string path)
    {
        var info = new FileInfo(path);
        string content;
        try { content = FileRetry.Run(() => File.ReadAllText(path, new UTF8Encoding(false, true))); }
        catch (DecoderFallbackException) { content = Decode(FileRetry.Run(() => File.ReadAllBytes(path))); }
        return new FileAttachment { Name = info.Name, Content = content, SizeBytes = info.Length };
    }

    // UTF-8 / UTF-16 first; otherwise the Windows code page of this PC (1250 on a Czech system).
    private static string Decode(byte[] bytes)
    {
        bool utf16 = bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF));
        try
        {
            using var reader = new StreamReader(new MemoryStream(bytes), new UTF8Encoding(false, !utf16), true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException)
        {
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            return Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.ANSICodePage).GetString(bytes);
        }
    }
}
