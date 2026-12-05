namespace DesktopHookService.UI.Mascot;

// Values are seconds, radians per second for oscillation, and WPF units for displacement.
internal static class SkitEngine
{
    internal const double Raise = .92;
    internal const double Lower = .96;
    internal const double FaceRecovery = 2;
    internal const double SmileHold = 4.2;

    internal static double Unit(double value) => Math.Clamp(value, 0, 1);
    internal static double Ease(double value)
    {
        double t = Unit(value);
        return t * t * (3 - 2 * t);
    }

    internal static double Ring(double time, double damping, double frequency)
        => time <= 0 ? 0 : Math.Exp(-time * damping) * Math.Sin(time * frequency);

    internal static double Reach(double time, double release, double weight, bool motion)
    {
        if (!motion) return time < Raise || time >= release ? 0 : 1;
        double lift = Ease(time / Raise) + weight * Ring(time - Raise, 6, 16);
        return lift * (1 - Ease((time - release) / Lower));
    }
}
