using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace DesktopHookService.Services;

public sealed class StudyCard
{
    [JsonPropertyName("question")] public string Question { get; set; } = "";
    [JsonPropertyName("answer")] public string Answer { get; set; } = "";
    [JsonPropertyName("wrong")] public List<string> Wrong { get; set; } = new(); // wrong quiz choices
}

// One deck per chat, encrypted with the saved-chat key and kept on this PC only.
public static class StudyDeck
{
    private static string FileFor(string chatId) => Path.Combine(AppPaths.LocalDir, "study", chatId + ".deck");

    // The AI may wrap the JSON in a code fence or a sentence, so only the outermost array is read.
    public static List<StudyCard> Parse(string reply)
    {
        int start = reply.IndexOf('['), end = reply.LastIndexOf(']');
        if (start < 0 || end <= start) return new();
        try
        {
            var cards = JsonSerializer.Deserialize<List<StudyCard>>(reply[start..(end + 1)]) ?? new();
            cards.RemoveAll(c => c == null || string.IsNullOrWhiteSpace(c.Question) || string.IsNullOrWhiteSpace(c.Answer));
            foreach (var card in cards)
                card.Wrong = (card.Wrong ?? new()).Where(w => !string.IsNullOrWhiteSpace(w) && w != card.Answer).Distinct().Take(3).ToList();
            return cards;
        }
        catch (JsonException) { return new(); }
    }

    public static void Save(string chatId, List<StudyCard> cards)
    {
        using var encryption = ChatEncryption.Open(createKey: true);
        string file = FileFor(chatId);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, encryption.Encrypt(JsonSerializer.Serialize(cards), "study:v1:" + chatId));
    }

    public static List<StudyCard> Load(string chatId)
    {
        try
        {
            if (!File.Exists(FileFor(chatId))) return new();
            using var encryption = ChatEncryption.Open(createKey: false);
            return Parse(encryption.Decrypt(File.ReadAllText(FileFor(chatId)), "study:v1:" + chatId));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException) { return new(); }
    }

    public static void Delete(string chatId)
    {
        try { File.Delete(FileFor(chatId)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}