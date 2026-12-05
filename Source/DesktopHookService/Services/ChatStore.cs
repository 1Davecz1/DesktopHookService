using System.IO;
using System.Security.Cryptography;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace DesktopHookService.Services;

// Saved conversations: one JSON file per chat, saved_chats\chat_<GUID>.json
public static class ChatStore
{
    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keeps Czech letters and quotes readable in the file
    };

    public static string Folder { get; set; } = AppPaths.SavedChatsDir;

    private const string ContextPrefix = "saved-chat:record:v2:";

    public static List<ChatSession> LoadAll() => LoadAll(out _);

    public static List<ChatSession> LoadAll(out int encryptedChatsUnavailable)
    {
        encryptedChatsUnavailable = 0;
        var list = new List<ChatSession>();
        if (!Directory.Exists(Folder)) return list;
        foreach (string file in Directory.GetFiles(Folder, "chat_*.json"))
        {
            try
            {
                string id = Path.GetFileNameWithoutExtension(file)["chat_".Length..];
                if (!Guid.TryParse(id, out _)) continue;
                using var encryption = ChatEncryption.Open(createKey: false);
                string record = encryption.Decrypt(FileRetry.Run(() => File.ReadAllText(file)), ContextPrefix + id);
                var chat = JsonSerializer.Deserialize<ChatSession>(record);
                if (chat == null || chat.Id != id) continue;
                Repair(chat);
                list.Add(chat);
            }
            catch (CryptographicException)
            {
                encryptedChatsUnavailable++;
            }
            catch (Exception)
            {
                // Skip a damaged file instead of failing to start.
            }
        }
        return Sort(list);
    }

    // Fields written as null are replaced, so the rest of the app can rely on them.
    private static void Repair(ChatSession chat)
    {
        chat.Title ??= "New chat";
        chat.Model ??= "claude";
        chat.Messages = (chat.Messages ?? new()).Where(m => m != null).ToList();
        foreach (var m in chat.Messages)
        {
            m.Role ??= "user";
            m.Content ??= "";
            m.Images ??= new();
            m.Files ??= new();
        }
    }

    // Pinned chats first, then the rest; inside each group the most recently used chat is on top.
    public static List<ChatSession> Sort(IEnumerable<ChatSession> chats) =>
        chats.OrderByDescending(c => c.IsPinned).ThenByDescending(c => c.UpdatedAt).ToList();

    public static void Save(ChatSession chat)
    {
        if (chat.IsTemporary) return;
        Directory.CreateDirectory(Folder);
        string temp = FileFor(chat) + ".tmp";
        using var encryption = ChatEncryption.Open(createKey: true);
        string record = encryption.Encrypt(JsonSerializer.Serialize(chat, Json), ContextPrefix + chat.Id);
        FileRetry.Run(() =>
        {
            File.WriteAllText(temp, record);
            File.Move(temp, FileFor(chat), overwrite: true);
        });
    }

    public static void Delete(ChatSession chat)
    {
        FileRetry.Run(() => File.Delete(FileFor(chat))); // does nothing if it's already gone
    }

    public static string FileFor(ChatSession chat) => Path.Combine(Folder, $"chat_{chat.Id}.json");
}
