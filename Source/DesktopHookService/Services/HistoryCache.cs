using System.IO;
using System.Text.Json;

namespace DesktopHookService.Services;

public class HistoryEntry
{
    public DateTime Time { get; set; } = DateTime.Now;
    public string Model { get; set; } = "claude";
    public string Question { get; set; } = "";
    public string Answer { get; set; } = "";
}

// Local copy of past answers in DesktopHookService\cache\history.json, searchable without HomeServer.
public class HistoryCache
{
    private const int MaxEntries = 500;
    private const string EncryptionContext = "client:history-cache:v1";
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    private readonly string _file;
    private readonly List<HistoryEntry> _entries;

    public HistoryCache(string file)
    {
        _file = file;
        _entries = Load(file);
    }

    public void Clear()
    {
        _entries.Clear();
        foreach (string file in new[] { _file, _file + ".tmp", _file + ".damaged" })
            if (Directory.Exists(Path.GetDirectoryName(file))) FileRetry.Run(() => File.Delete(file));
    }

    public void Add(string model, string question, string answer)
    {
        _entries.Insert(0, new HistoryEntry { Model = model, Question = question, Answer = answer });
        if (_entries.Count > MaxEntries) _entries.RemoveRange(MaxEntries, _entries.Count - MaxEntries);
        if (!RelayCrypto.Enabled) return;
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        string temp = _file + ".tmp";
        string json = RelayCrypto.Seal(JsonSerializer.Serialize(_entries, Json), EncryptionContext);
        FileRetry.Run(() =>
        {
            File.WriteAllText(temp, json);
            File.Move(temp, _file, overwrite: true);
        });
    }

    // Every word of the query must appear in the question or the answer.
    public List<HistoryEntry> Search(string query, int limit = 30)
    {
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return _entries
            .Where(e => words.All(w => e.Question.Contains(w, StringComparison.OrdinalIgnoreCase)
                                    || e.Answer.Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Take(limit)
            .ToList();
    }

    private static List<HistoryEntry> Load(string file)
    {
        try
        {
            if (!RelayCrypto.Enabled || !File.Exists(file)) return new();
            string json = RelayCrypto.Open(FileRetry.Run(() => File.ReadAllText(file)), EncryptionContext);
            var list = JsonSerializer.Deserialize<List<HistoryEntry>>(json) ?? new();
            // Entries or fields written as null would break searching.
            return list.Where(e => e != null && e.Question != null && e.Answer != null && e.Model != null).ToList();
        }
        catch (Exception)
        {
            // Keep the damaged file for a manual look instead of overwriting it.
            try { File.Copy(file, file + ".damaged", overwrite: true); } catch (IOException) { }
            return new();
        }
    }
}
