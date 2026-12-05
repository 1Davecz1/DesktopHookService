using System.IO;
using System.Text.Json;
using System.Threading;

namespace DesktopHookService.Services;

internal static class LifetimeAnalytics
{
    internal sealed class Totals
    {
        public long Messages { get; set; }
        public long Input { get; set; }
        public long Output { get; set; }
        public long Tokens { get; set; }
        public Dictionary<string, long> Models { get; set; } = new();
        public Dictionary<string, DailyTotals> Days { get; set; } = new();
    }

    internal sealed class DailyTotals
    {
        public Dictionary<string, long> Projects { get; set; } = new();
        public Dictionary<string, long> Providers { get; set; } = new();
        public Dictionary<string, long> Attachments { get; set; } = new();
    }

    private static string FilePath => Path.Combine(AppPaths.LocalDir, "lifetime-analytics.json");
    private static readonly Mutex Gate = new(false, @"Local\DesktopHookService.LifetimeAnalytics");

    public static Totals? Read(IEnumerable<ChatSession> chats) => Update(chats, null);
    public static void Initialize(IEnumerable<ChatSession> chats) => Read(chats);
    public static void RecordSent(string model) => Update(null, totals => AddMessage(totals, model));
    public static void RecordUsage(RelayUsage usage, string project, string provider, int attachments) =>
        Update(null, totals =>
        {
            AddUsage(totals, usage);
            string date = DateTime.Today.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture);
            if (!totals.Days.TryGetValue(date, out var day)) totals.Days[date] = day = new DailyTotals();
            long count = usage.TotalTokens ?? usage.InputTokens + usage.OutputTokens;
            Add(day.Projects, project);
            Add(day.Providers, provider);
            Add(day.Attachments, attachments switch { 0 => "No attachments", 1 => "One attachment", _ => "Multiple attachments" });
            void Add(Dictionary<string, long> group, string key) => group[key] = group.GetValueOrDefault(key) + count;
        });

    private static void AddMessage(Totals totals, string model)
    {
        totals.Messages++;
        totals.Models[model] = totals.Models.GetValueOrDefault(model) + 1;
    }

    private static void AddUsage(Totals totals, RelayUsage usage)
    {
        totals.Input += usage.InputTokens;
        totals.Output += usage.OutputTokens;
        totals.Tokens += usage.TotalTokens ?? usage.InputTokens + usage.OutputTokens;
    }

    private static Totals Backfill(IEnumerable<ChatSession> chats)
    {
        var totals = new Totals();
        foreach (ChatSession chat in chats.Where(chat => !chat.IsTemporary))
        {
            for (int i = 0; i < chat.Messages.Count; i++)
            {
                ChatMessage message = chat.Messages[i];
                if (message.Role == "user")
                {
                    ChatMessage? answer = i + 1 < chat.Messages.Count && chat.Messages[i + 1].Role == "assistant"
                        ? chat.Messages[i + 1] : null;
                    if (answer?.Model != "devrelay")
                        AddMessage(totals, answer?.ModelUsed ?? EngineNames.Label(message.Model));
                }
                else if (message.Usage is { } usage) AddUsage(totals, usage);
            }
        }
        return totals;
    }

    private static Totals? Update(IEnumerable<ChatSession>? chats, Action<Totals>? change)
    {
        bool acquired = false;
        try
        {
            try { acquired = Gate.WaitOne(250); }
            catch (AbandonedMutexException) { acquired = true; }
            if (!acquired) return null;

            bool exists = File.Exists(FilePath);
            if (!exists && chats == null) return null;
            var totals = exists
                ? JsonSerializer.Deserialize<Totals>(File.ReadAllText(FilePath))
                : Backfill(chats!);
            if (totals?.Models == null) return null;
            change?.Invoke(totals);
            if (!exists || change != null)
            {
                Directory.CreateDirectory(AppPaths.LocalDir);
                string temp = FilePath + ".tmp";
                try
                {
                    File.WriteAllText(temp, JsonSerializer.Serialize(totals));
                    File.Move(temp, FilePath, overwrite: true);
                }
                finally { File.Delete(temp); }
            }
            return totals;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
        finally { if (acquired) Gate.ReleaseMutex(); }
    }
}
