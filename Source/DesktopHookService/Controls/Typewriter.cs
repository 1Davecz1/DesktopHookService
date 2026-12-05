using System.Diagnostics;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Threading;

namespace DesktopHookService.Controls;

// Reveals a message word by word. Each segment is one element of the bubble (a text block or a code block).
public class Typewriter
{
    private const double MillisecondsPerWord = 20;

    private record Segment(UIElement Element, string Text, Action<string> Show, List<int> WordEnds);

    private readonly List<Segment> _segments = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(15) };
    private readonly Stopwatch _clock = new();
    private int _segment;   // segment being typed
    private int _word;      // words of that segment already shown
    private int _done;      // words shown in total

    public bool IsRunning => _timer.IsEnabled;
    public event Action? Progressed;

    public Typewriter() => _timer.Tick += (_, _) => Step();

    public void Add(UIElement element, string text, Action<string> show)
    {
        var ends = Regex.Matches(text, @"\s*\S+\s*").Select(m => m.Index + m.Length).ToList();
        _segments.Add(new Segment(element, text, show, ends));
    }

    public void Start()
    {
        foreach (var s in _segments) s.Element.Visibility = Visibility.Collapsed;
        _clock.Restart();
        _timer.Start();
    }

    // Shows everything at once (click on the bubble, or leaving the chat).
    public void Complete()
    {
        if (!IsRunning) return;
        _timer.Stop();
        foreach (var s in _segments.Skip(_segment))
        {
            s.Show(s.Text);
            s.Element.Visibility = Visibility.Visible;
        }
        Progressed?.Invoke();
    }

    // The word count follows the clock, so the speed stays 20 ms per word even if timer ticks come late.
    private void Step()
    {
        int target = (int)(_clock.Elapsed.TotalMilliseconds / MillisecondsPerWord);
        while (_done < target && _segment < _segments.Count)
        {
            var s = _segments[_segment];
            int take = Math.Min(target - _done, s.WordEnds.Count - _word);
            _word += take;
            _done += take;
            bool finished = _word >= s.WordEnds.Count;
            s.Show(finished ? s.Text : s.Text[..s.WordEnds[_word - 1]]);
            s.Element.Visibility = Visibility.Visible;
            if (!finished) break;
            _segment++;
            _word = 0;
        }
        if (_segment >= _segments.Count) _timer.Stop();
        Progressed?.Invoke();
    }
}
