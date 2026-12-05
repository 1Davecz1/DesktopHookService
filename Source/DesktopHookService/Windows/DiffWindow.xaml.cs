using System.IO;
using System.Windows;
using DesktopHookService.Services;

namespace DesktopHookService;

// Shown before an existing file is replaced. DialogResult is true only after "Confirm Overwrite".
public partial class DiffWindow : Window
{
    private const long MaxBytes = 2_000_000;

    public DiffWindow(string path, string newText)
    {
        InitializeComponent();
        PathText.Text = path;

        if (new FileInfo(path).Length > MaxBytes)
        {
            SummaryText.Text = "The existing file is over 2 MB, too large to compare here. Overwriting replaces all of it.";
            return;
        }
        string oldText = File.ReadAllText(path);
        if (oldText.Contains('\0'))
        {
            SummaryText.Text = "The existing file isn't a text file. Overwriting replaces all of it.";
            return;
        }

        var rows = LineDiff.Compare(oldText, newText);
        Rows.ItemsSource = rows;
        int removed = rows.Count(r => r.Removed), added = rows.Count(r => r.Added);
        SummaryText.Text = removed + added == 0
            ? "Both have the same lines."
            : $"{removed} line(s) removed (red), {added} line(s) added (green).";

        // start at the first difference
        int first = rows.FindIndex(r => r.Removed || r.Added);
        if (first > 0) Loaded += (_, _) => Rows.ScrollIntoView(rows[Math.Min(rows.Count - 1, first + 10)]);
    }

    private void Confirm_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
