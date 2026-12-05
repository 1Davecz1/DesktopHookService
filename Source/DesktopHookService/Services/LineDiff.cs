namespace DesktopHookService.Services;

// One row of a side-by-side comparison. Left = the file as it is, right = what would replace it.
public record DiffRow(int? LeftNumber, string Left, int? RightNumber, string Right, bool Removed, bool Added);

public static class LineDiff
{
    private const long MaxCells = 6_000_000; // beyond this the changed middle part isn't matched line by line

    public static List<string> Lines(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1); // the final newline
        return lines;
    }

    public static List<DiffRow> Compare(string oldText, string newText)
    {
        List<string> a = Lines(oldText), b = Lines(newText);
        var rows = new List<DiffRow>();

        // Identical start and end need no work.
        int start = 0;
        while (start < a.Count && start < b.Count && a[start] == b[start]) start++;
        int end = 0;
        while (end < a.Count - start && end < b.Count - start && a[^(end + 1)] == b[^(end + 1)]) end++;
        for (int i = 0; i < start; i++) rows.Add(new DiffRow(i + 1, a[i], i + 1, b[i], false, false));

        int n = a.Count - start - end, m = b.Count - start - end;
        var removed = new List<int>();
        var added = new List<int>();

        // Pairs up pending removed and added lines so they sit next to each other.
        void Flush()
        {
            for (int k = 0; k < Math.Max(removed.Count, added.Count); k++)
            {
                bool left = k < removed.Count, right = k < added.Count;
                rows.Add(new DiffRow(
                    left ? removed[k] + 1 : null, left ? a[removed[k]] : "",
                    right ? added[k] + 1 : null, right ? b[added[k]] : "",
                    left, right));
            }
            removed.Clear();
            added.Clear();
        }

        if ((long)n * m > MaxCells)
        {
            removed.AddRange(Enumerable.Range(start, n));
            added.AddRange(Enumerable.Range(start, m));
        }
        else
        {
            // longest common subsequence of the changed middle part
            var length = new int[n + 1, m + 1];
            for (int i = n - 1; i >= 0; i--)
                for (int j = m - 1; j >= 0; j--)
                    length[i, j] = a[start + i] == b[start + j] ? length[i + 1, j + 1] + 1 : Math.Max(length[i + 1, j], length[i, j + 1]);

            for (int i = 0, j = 0; i < n || j < m;)
            {
                if (i < n && j < m && a[start + i] == b[start + j])
                {
                    Flush();
                    rows.Add(new DiffRow(start + i + 1, a[start + i], start + j + 1, b[start + j], false, false));
                    i++;
                    j++;
                }
                else if (j >= m || (i < n && length[i + 1, j] >= length[i, j + 1])) removed.Add(start + i++);
                else added.Add(start + j++);
            }
        }
        Flush();

        for (int k = end; k > 0; k--)
            rows.Add(new DiffRow(a.Count - k + 1, a[^k], b.Count - k + 1, b[^k], false, false));
        return rows;
    }
}
