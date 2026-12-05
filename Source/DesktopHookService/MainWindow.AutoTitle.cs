using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class MainWindow
{
    private bool _readingTitles;

    private async Task ReadPendingTitlesAsync()
    {
        if (_readingTitles || _watcherState != WatcherState.Online) return;
        var pending = _chats.Where(chat => chat.PendingTitleRequest != null).Take(100).ToArray();
        if (pending.Length == 0) return;
        _readingTitles = true;
        try
        {
            foreach (var chat in pending)
            {
                string? expected = chat.PendingTitleRequest;
                if (expected == null || !Guid.TryParse(chat.Id, out _)) continue;
                string file = Path.Combine(AppPaths.OutDir, $"title_{chat.Id}.json");
                string? title = await Task.Run(() => ReadTitle(file, chat.Id, expected));
                if (title == null || chat.PendingTitleRequest != expected || !_chats.Contains(chat)) continue;
                chat.Title = title;
                chat.PendingTitleRequest = null;
                TrySaveChat(chat);
                if (chat == _current) ChatTitle.Text = chat.DisplayTitle;
                RefreshSidebar();
                _ = Task.Run(() =>
                {
                    try { File.Delete(file); }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                });
            }
        }
        finally { _readingTitles = false; }
    }

    private static string? ReadTitle(string file, string chatId, string requestId)
    {
        try
        {
            if (!File.Exists(file) || new FileInfo(file).Length > 4096) return null;
            string text = File.ReadAllText(file);
            if (RelayCrypto.Enabled) text = RelayCrypto.Open(text, "title:" + chatId);
            using JsonDocument data = JsonDocument.Parse(text);
            var root = data.RootElement;
            if (root.GetProperty("chatId").GetString() != chatId || root.GetProperty("requestId").GetString() != requestId) return null;
            string? title = root.GetProperty("title").GetString()?.Trim();
            return title is { Length: > 0 and <= 100 } && !title.Any(char.IsControl) ? title : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or CryptographicException or FormatException or InvalidOperationException or KeyNotFoundException)
        { return null; }
    }
}
