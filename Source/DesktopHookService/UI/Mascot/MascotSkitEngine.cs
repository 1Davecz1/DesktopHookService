namespace DesktopHookService.UI.Mascot;

internal sealed class MascotSkitEngine
{
    internal const double Lift = .6, Hold = .7, Lower = .4, Cycle = Lift + Hold + Lower;
    internal event Action<double>? OnStatusChanged;
    internal event Action<int>? OnPuffExecuted;
    internal event Action? OnPropDisposed;

    internal void StatusChanged(double level) => OnStatusChanged?.Invoke(level);
    internal void PuffExecuted(int puff) => OnPuffExecuted?.Invoke(puff);
    internal void PropDisposed() => OnPropDisposed?.Invoke();

    internal static double PuffReach(double time, int count)
    {
        if (time >= count * Cycle) return .28 * (1 - SkitEngine.Ease((time - count * Cycle) / .3));
        double phase = time % Cycle;
        return phase < Lift ? .28 + .72 * SkitEngine.Ease(phase / Lift) :
            1 - .72 * SkitEngine.Ease((phase - Lift - Hold) / Lower);
    }

    internal static (double Y, double Flight, bool Resting) Flight(double elapsed, double startY, double floor)
    {
        const double gravity = 600, restitution = .35;
        double velocity = -150;
        double remaining = elapsed;
        for (int arc = 0; arc < 3; arc++)
        {
            double hit = (-velocity + Math.Sqrt(velocity * velocity + 2 * gravity * (floor - startY))) / gravity;
            if (remaining < hit)
                return (startY + velocity * remaining + .5 * gravity * remaining * remaining, elapsed, false);
            remaining -= hit;
            velocity = -(velocity + gravity * hit) * restitution;
            startY = floor;
        }
        return (floor, elapsed - remaining, true);
    }
}
