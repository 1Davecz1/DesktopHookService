using System.Diagnostics;

namespace DesktopHookService.UI.Mascot;

internal sealed class ClickTracker
{
    private readonly Queue<long> _clicks = new(8);
    internal int Add()
    {
        long now = Stopwatch.GetTimestamp();
        while (_clicks.TryPeek(out long oldest) && Stopwatch.GetElapsedTime(oldest, now).TotalSeconds > 3)
            _clicks.Dequeue();
        _clicks.Enqueue(now);
        return _clicks.Count;
    }

    internal void Clear() => _clicks.Clear();
}
