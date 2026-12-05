using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using DesktopHookService.Controls;

namespace DesktopHookService;

// The bubble shown while an answer is on its way: a running clock, then the text as it streams in.
public sealed class LiveReply
{
    private readonly TextBlock _header = new() { FontStyle = FontStyles.Italic, Foreground = MessageRenderer.Brush("#A1A1AA") };
    // Selectable text - muzes zkopirovat jen par slov a neseris celej prompt (i behem streamovani)
    private readonly TextBox _body = MessageRenderer.Selectable(new TextBox
    {
        TextWrapping = TextWrapping.Wrap,
        Margin = new Thickness(0, 6, 0, 0),
        Visibility = Visibility.Collapsed,
    });
    private readonly StringBuilder _text = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private readonly DateTime _started = DateTime.Now;
    private readonly string _name;
    private readonly Func<bool> _serverOnline;

    public Border Bubble { get; }
    public string Text => _text.ToString();

    public LiveReply(string name, Func<bool> serverOnline)
    {
        (_name, _serverOnline) = (name, serverOnline);
        var stack = new StackPanel();
        stack.Children.Add(_header);
        stack.Children.Add(_body);
        Bubble = new Border
        {
            Child = stack,
            Padding = new Thickness(14, 10, 14, 10),
            Margin = new Thickness(0, 6, 80, 6),
            CornerRadius = new CornerRadius(10),
            Background = MessageRenderer.Brush("#27272A"),
        };
        _timer.Tick += (_, _) => UpdateHeader();
        UpdateHeader();
        _timer.Start();
    }

    public void Append(string piece)
    {
        _text.Append(piece);
        _body.AppendText(piece); // appending keeps what you have highlighted
        _body.Visibility = Visibility.Visible;
        UpdateHeader();
    }

    public void Stop() => _timer.Stop();

    private void UpdateHeader()
    {
        string doing = _text.Length > 0 ? "is writing" : _serverOnline() ? "is thinking" : "is waiting for HomeServer";
        _header.Text = $"{_name} {doing}…  {(int)(DateTime.Now - _started).TotalSeconds}s";
    }
}
