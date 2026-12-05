using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using DesktopHookService.Services;

namespace DesktopHookService.UI.Controls;

public readonly record struct CodeRun(string Text, Brush Brush);

// One source line. Its coloured runs are built only when the ListBox first realises the row.
public sealed class CodeLine
{
    private readonly HighlightedText _source;
    private readonly int _start, _end;
    private IReadOnlyList<CodeRun>? _runs;

    internal CodeLine(HighlightedText source, int number, int digits, int start, int end)
    {
        _source = source;
        _start = start;
        _end = end;
        Index = number;
        NumberText = number.ToString().PadLeft(digits);
    }

    public int Index { get; }
    public string NumberText { get; }
    public string Text => _source.Code.Substring(_start, _end - _start);
    public IReadOnlyList<CodeRun> Runs => _runs ??= _source.BuildRuns(_start, _end);
}

internal sealed class HighlightedText(string code, List<SyntaxToken> tokens)
{
    public string Code { get; } = code;

    public IReadOnlyList<CodeRun> BuildRuns(int start, int end)
    {
        var runs = new List<CodeRun>();
        if (end <= start) return runs;

        // first token that ends after the line start
        int lo = 0, hi = tokens.Count;
        while (lo < hi)
        {
            int mid = (lo + hi) / 2;
            if (tokens[mid].End <= start) lo = mid + 1; else hi = mid;
        }

        int pos = start;
        for (int k = lo; k < tokens.Count && tokens[k].Start < end; k++)
        {
            var t = tokens[k];
            int s = Math.Max(t.Start, start), e = Math.Min(t.End, end);
            if (s > pos) runs.Add(new CodeRun(Code.Substring(pos, s - pos), VsDarkPalette.Plain));
            if (e > s) runs.Add(new CodeRun(Code.Substring(s, e - s), VsDarkPalette.For(t.Type)));
            pos = Math.Max(pos, e);
        }
        if (pos < end) runs.Add(new CodeRun(Code.Substring(pos, end - pos), VsDarkPalette.Plain));
        return runs;
    }
}

// Visual Studio Dark code view: line-number gutter, virtualised rows, all colouring done locally.
public partial class VSCodePreviewer : UserControl
{
    private int _version;

    public VSCodePreviewer()
    {
        InitializeComponent();
        Lines.PreviewKeyDown += OnKeyDown;
    }

    // Colours one line's TextBlock from its runs; set through binding in the row template.
    public static readonly DependencyProperty RunsProperty = DependencyProperty.RegisterAttached(
        "Runs", typeof(IReadOnlyList<CodeRun>), typeof(VSCodePreviewer), new PropertyMetadata(null, OnRunsChanged));

    public static IReadOnlyList<CodeRun>? GetRuns(DependencyObject d) => (IReadOnlyList<CodeRun>?)d.GetValue(RunsProperty);
    public static void SetRuns(DependencyObject d, IReadOnlyList<CodeRun>? value) => d.SetValue(RunsProperty, value);

    private static void OnRunsChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBlock block) return;
        block.Inlines.Clear();
        if (e.NewValue is not IReadOnlyList<CodeRun> runs) return;
        foreach (var run in runs)
            block.Inlines.Add(new Run(run.Text) { Foreground = run.Brush });
    }

    public string Code { get; private set; } = "";
    public string SourceLanguage { get; private set; } = "";

    // `languageHint` is a fence header ("csharp", "luau", "sql") or a file name / extension ("Foo.cs").
    public async void SetCode(string code, string languageHint)
    {
        code ??= "";
        Code = code;
        SourceLanguage = languageHint ?? "";
        int version = ++_version;
        string key = CodeLanguage.Key(SourceLanguage);

        LanguageLabel.Text = CodeLanguage.Label(SourceLanguage);

        // Big inputs are lexed off the UI thread; small ones synchronously so there is no flash.
        List<SyntaxToken> tokens = code.Length > 20_000
            ? await Task.Run(() => ClientSyntaxHighlighter.Tokenize(code, key))
            : ClientSyntaxHighlighter.Tokenize(code, key);
        if (version != _version) return; // a newer SetCode call replaced this one

        var source = new HighlightedText(code, tokens);
        var starts = new List<int> { 0 };
        for (int i = 0; i < code.Length; i++)
            if (code[i] == '\n') starts.Add(i + 1);
        if (starts.Count > 1 && starts[^1] == code.Length) starts.RemoveAt(starts.Count - 1); // trailing newline
        int digits = Math.Max(2, starts.Count.ToString().Length);

        var lines = new List<CodeLine>(starts.Count);
        for (int n = 0; n < starts.Count; n++)
        {
            int start = starts[n];
            int end = n + 1 < starts.Count ? starts[n + 1] - 1 : code.Length;
            if (end > start && code[end - 1] == '\r') end--;
            if (end < start) end = start;
            lines.Add(new CodeLine(source, n + 1, digits, start, end));
        }
        Lines.ItemsSource = lines;
        CountLabel.Text = lines.Count == 1 ? "1 line" : $"{lines.Count:N0} lines";
    }

    // Ctrl+C copies the selected lines (or everything when nothing is selected): raw text, no colours.
    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.C || Keyboard.Modifiers != ModifierKeys.Control) return;
        e.Handled = true;
        string text;
        if (Lines.SelectedItems.Count == 0) text = Code;
        else
        {
            var picked = Lines.SelectedItems.Cast<CodeLine>().OrderBy(l => l.Index);
            var sb = new StringBuilder();
            foreach (var line in picked) sb.Append(line.Text).Append('\n');
            text = sb.ToString().TrimEnd('\n');
        }
        try { Clipboard.SetText(text); }
        catch (System.Runtime.InteropServices.ExternalException) { }
    }
}
