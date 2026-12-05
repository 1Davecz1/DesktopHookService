using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace DesktopHookService;

// Compact always-on-top pill. It stays visible in the taskbar under its own name.
public partial class MiniWindow : Window
{
    public event Action<string>? Submitted;
    public event Action? ExpandRequested;
    public event Action? ExitRequested;

    public MiniWindow()
    {
        InitializeComponent();
        // Keep the bottom edge in the corner when the pill grows or shrinks.
        SizeChanged += (_, _) => PinToCorner();
    }

    public void PinToCorner()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Right - ActualWidth - 16;
        Top = area.Bottom - ActualHeight - 16;
    }

    public void SetStatus(Brush colour, string text)
    {
        Dot.Fill = colour;
        StatusText.Text = text;
    }

    public void ShowSnippet(string text)
    {
        // Plain text only: code blocks become "[code]", Markdown marks are dropped.
        string plain = Regex.Replace(text, @"```[\s\S]*?(```|$)", " [code] ").Replace("`", "").Replace("**", "");
        plain = Regex.Replace(plain, @"(?m)^#{1,6}\s+", "");
        string line = Regex.Replace(plain, @"\s+", " ").Trim();
        Snippet.Text = line.Length > 160 ? line[..160] + "…" : line;
    }

    public void PutText(string text)
    {
        Prompt.Text = text;
        Prompt.CaretIndex = text.Length;
        Prompt.Focus();
    }

    private void Prompt_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        if (Prompt.Text.Trim().Length > 0) Submitted?.Invoke(Prompt.Text.Trim());
    }

    public void ClearPrompt() => Prompt.Clear();

    private void Pill_Click(object sender, MouseButtonEventArgs e)
    {
        // Clicks inside the prompt box are for typing, not for expanding.
        if (Prompt.IsMouseOver) return;
        ExpandRequested?.Invoke();
    }

    private void Expand_Click(object sender, RoutedEventArgs e) => ExpandRequested?.Invoke();
    private void Close_Click(object sender, RoutedEventArgs e) => ExitRequested?.Invoke();
}
