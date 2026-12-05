using System.Diagnostics;

namespace DesktopHookService.UI.Mascot;

internal sealed class MascotStatusController
{
    internal const double Threshold = .15;
    private double _level;
    private long _drinkTime;
    private double _nextHiccup;
    private double _lastHiccup = double.NegativeInfinity;
    internal double TipsyLevel => Math.Max(0, _level - Stopwatch.GetElapsedTime(_drinkTime).TotalSeconds / 25);
    internal void Drink()
    {
        _level = Math.Min(1, TipsyLevel + .55);
        _drinkTime = Stopwatch.GetTimestamp();
    }

    internal double Hiccup(double time, double level)
    {
        if (time >= _nextHiccup)
        {
            _nextHiccup = time + 4;
            if (level > Threshold && Random.Shared.NextDouble() < .15) _lastHiccup = time;
        }
        return time - _lastHiccup;
    }

    internal void ResetHiccup(double time) { _nextHiccup = time + 4; _lastHiccup = double.NegativeInfinity; }
}
