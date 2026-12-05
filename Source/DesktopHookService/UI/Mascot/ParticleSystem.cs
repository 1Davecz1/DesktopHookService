using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace DesktopHookService.UI.Mascot;

internal sealed class ParticleSystem
{
    // One fixed pool per scene. Delays are seconds; radii and travel are WPF units.
    private readonly Particle[] _pool;
    private readonly bool _bubbles, _tight, _lingering;

    private sealed record Particle(Ellipse Art, TranslateTransform Position, ScaleTransform Scale,
        double Delay, double Radius, double Phase, double Life);

    internal ParticleSystem(Canvas layer, int count, Color color, bool bubbles, bool lingering = false, bool tight = false)
    {
        _bubbles = bubbles;
        _tight = tight;
        _lingering = lingering;
        _pool = new Particle[count];
        for (int i = 0; i < count; i++)
        {
            double radius = bubbles ? .8 + Random.Shared.NextDouble() : tight ? 1 : 2.4 + Random.Shared.NextDouble() * 2;
            Brush fill;
            if (bubbles) fill = new SolidColorBrush(color);
            else
            {
                Color edge = color;
                edge.A = 0;
                fill = new RadialGradientBrush(color, edge);
            }
            fill.Freeze();
            var position = new TranslateTransform();
            var scale = new ScaleTransform();
            var transforms = new TransformGroup();
            transforms.Children.Add(scale);
            transforms.Children.Add(position);
            var art = new Ellipse { Width = radius * 2, Height = radius * 2, Fill = fill,
                RenderTransform = transforms, RenderTransformOrigin = new Point(.5, .5), Opacity = 0 };
            layer.Children.Add(art);
            _pool[i] = new(art, position, scale, i * (bubbles ? .16 : tight ? .09 : lingering ? .055 : .11), radius,
                Random.Shared.NextDouble() * Math.Tau, (lingering ? 2.2 : .7) + Random.Shared.NextDouble() * .6);
        }
    }

    internal void Update(double seconds, double x, double y, bool motion)
    {
        foreach (var p in _pool)
        {
            double age = (seconds - p.Delay) / p.Life;
            if (age < 0 || age >= 1) { p.Art.Opacity = 0; continue; }
            double drift = motion ? age : .32;
            double wave = Math.Sin(drift * 11 + p.Phase) + .4 * Math.Sin(drift * 23 + p.Phase);
            if (_lingering) wave = 2 * GradientNoise(drift * 4 + p.Phase);
            p.Position.X = x - p.Radius + wave * (_bubbles ? .7 : _tight ? .65 : 6 * drift);
            p.Position.Y = y - p.Radius - (_bubbles ? 8 * drift : (_tight ? 19 : 26) * (1 - Math.Exp(-3 * drift)));
            p.Scale.ScaleX = p.Scale.ScaleY = _bubbles ? 1 : 1 + (_tight ? .9 : 3.2) * drift;
            p.Art.Opacity = (_bubbles ? .82 : .68) * Math.Min(1, age * 10) * Math.Pow(1 - age, _bubbles ? .45 : 1.6);
        }
    }

    private static double GradientNoise(double x)
    {
        int cell = (int)Math.Floor(x);
        double t = x - cell;
        double blend = t * t * t * (t * (t * 6 - 15) + 10);
        double left = ((cell * 47 ^ cell * 13 >> 2) & 1) == 0 ? t : -t;
        double right = (((cell + 1) * 47 ^ (cell + 1) * 13 >> 2) & 1) == 0 ? t - 1 : 1 - t;
        return left + (right - left) * blend;
    }
}
