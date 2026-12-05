using System.Globalization;
using System.Text.RegularExpressions;

namespace DesktopHookService.Services;

// Sidebar search. Every term must appear in the title, a date, a message or an attached file.
// "quoted words" match as a phrase, -word excludes, and accents are ignored (reseni finds řešení).
public static class ChatSearch
{
    private const CompareOptions Loose = CompareOptions.IgnoreCase | CompareOptions.IgnoreNonSpace;

    public static bool Matches(ChatSession chat, string query) =>
        Terms(query).All(term => Contains(chat, term.Text) != term.Excluded);

    // A short piece of the first message or file that matched, or null when the title already shows why.
    public static string? Snippet(ChatSession chat, string query)
    {
        foreach (var (word, excluded) in Terms(query))
        {
            if (excluded || Find(chat.Title, word) >= 0) continue;
            foreach (string text in Texts(chat))
            {
                int at = Find(text, word);
                if (at < 0) continue;
                int start = Math.Max(0, at - 20), length = Math.Min(text.Length - start, 70);
                string piece = Regex.Replace(text.Substring(start, length), @"\s+", " ").Trim();
                return (start > 0 ? "…" : "") + piece + (start + length < text.Length ? "…" : "");
            }
        }
        return null;
    }

    private static IEnumerable<(string Text, bool Excluded)> Terms(string query)
    {
        foreach (Match match in Regex.Matches(query, "(-?)(?:\"([^\"]*)\"?|(\\S+))"))
        {
            string text = match.Groups[2].Success ? match.Groups[2].Value : match.Groups[3].Value;
            // a lone "-" is still being typed
            if (text.Length > 0 && !(text == "-" && match.Groups[1].Length == 0))
                yield return (text, match.Groups[1].Length > 0);
        }
    }

    private static int Find(string text, string word) => CultureInfo.InvariantCulture.CompareInfo.IndexOf(text, word, Loose);

    private static IEnumerable<string> Texts(ChatSession chat) =>
        chat.Messages.SelectMany(m => m.Files.SelectMany(f => new[] { f.Name, f.Content }).Prepend(m.Content));

    private static bool Contains(ChatSession chat, string word)
    {
        bool Has(string text) => Find(text, word) >= 0;

        if (Has(chat.Title)) return true;
        foreach (var date in new[] { chat.CreatedAt, chat.UpdatedAt })
            if (Has(date.ToString("dd.MM.yyyy")) || Has(date.ToString("yyyy-MM-dd")) || Has(date.ToString("d.M.yyyy"))) return true;
        return Texts(chat).Any(Has);
    }
}