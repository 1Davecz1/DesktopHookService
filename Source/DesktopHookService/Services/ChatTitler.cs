namespace DesktopHookService.Services;

// Automatic chat title: the first words of the first message (up to 6 words, at most 30 characters).
public static class ChatTitler
{
    private const int MaxWords = 6, MaxLength = 30;

    public static string FromPrompt(string prompt)
    {
        var words = prompt.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Trim('`', '#', '*').Length > 0)
            .Select(w => w.Trim('`', '#', '*'))
            .ToList();
        if (words.Count == 0) return "New chat";

        string title = words[0];
        int used = 1;
        while (used < words.Count && used < MaxWords && title.Length + 1 + words[used].Length <= MaxLength)
            title += " " + words[used++];

        if (title.Length > MaxLength) return title[..(MaxLength - 1)] + "…"; // one very long first word
        return title.TrimEnd('.', ',', ':', ';');
    }
}
