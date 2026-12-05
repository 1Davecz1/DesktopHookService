using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DesktopHookService.UI.Mascot;

namespace DesktopHookService;

public partial class MainWindow
{
    private enum PipReaction { Startle, Annoyed, Vibrate, Shield, Glitch, Spin, Choke, Spill, Display }

    private readonly ClickTracker _pipClicks = new();
    private CancellationTokenSource? _pipClickReaction;
    private CancellationTokenSource? _pipAction;
    private PipSkit? _pipActiveSkit;
    private Point _pipGripPosition;
    private long _pipShieldSince;
    private int _pipFaceMode;
    private static readonly Brush PipNormalAntenna = MakeFrozenPipBrush("#FFC5A8");
    private static readonly Brush PipYellowAntenna = MakeFrozenPipBrush("#FFE26D");
    private static readonly Brush PipOrangeAntenna = MakeFrozenPipBrush("#FF883F");
    private static readonly Brush PipBlueAntenna = MakeFrozenPipBrush("#74E9FF");
    private static readonly Brush PipDisplayBackground = MakeFrozenPipBrush("#20274B");
    private static readonly Brush PipVisor = MakeFrozenPipBrush("#697B9F");
    private static readonly Brush PipScreenInk = MakeFrozenPipBrush("#D5F9FF");
    private static readonly Brush PipMatrixInk = MakeFrozenPipBrush("#83F39D");
    private static readonly string[] PipBinary = ["0101", "1010", "0110", "1001"];
    private static readonly string[] PipMatrix = ["0110\n1011", "1011\n1100", "1100\n0101", "0101\n0110"];

    private void OnMascotClicked(object sender, MouseButtonEventArgs e)
    {
        e.Handled = RoutePipClick(e.GetPosition(PipBodyCanvas), e.ClickCount);
    }

    private bool RoutePipClick(Point point, int clickCount)
    {
        if (_pipShieldSince != 0 && Stopwatch.GetElapsedTime(_pipShieldSince).TotalSeconds < 4) return true;

        bool antenna = point.X is >= 44 and <= 66 && point.Y is >= 1 and <= 28;
        bool chest = point.X is >= 41 and <= 56 && point.Y is >= 63 and <= 74;
        if (!antenna && !chest && (point.X is < 15 or > 81 || point.Y is < 22 or > 82)) return false;

        int clicks = _pipClicks.Add();
        var reaction = clicks switch
        {
            >= 8 => PipReaction.Shield,
            _ when clickCount == 2 => PipReaction.Spin,
            _ when antenna => PipReaction.Glitch,
            _ when chest => PipReaction.Display,
            >= 5 => PipReaction.Vibrate,
            >= 3 => PipReaction.Annoyed,
            _ => PipReaction.Startle
        };
        if (reaction == PipReaction.Display) _pipFaceMode = (_pipFaceMode + 1) % 3;

        PipSkit? interrupted = null;
        if (reaction is PipReaction.Startle or PipReaction.Annoyed or PipReaction.Vibrate or PipReaction.Shield &&
            _pipAction is { IsCancellationRequested: false })
        {
            interrupted = _pipActiveSkit;
            _pipAction.Cancel();
            ResetPipProps();
            if (reaction != PipReaction.Shield && interrupted.HasValue)
                reaction = interrupted is PipSkit.Cigarette or PipSkit.Vape or PipSkit.Cartridge
                    ? PipReaction.Choke : PipReaction.Spill;
        }

        if (reaction == PipReaction.Shield)
        {
            _pipShieldSince = Stopwatch.GetTimestamp();
            _pipClicks.Clear();
        }

        StartPipClickReaction(reaction, point, interrupted);
        return true;
    }

    private void StartPipClickReaction(PipReaction reaction, Point pointer, PipSkit? interrupted)
    {
        StopPipClicks();
        var action = new CancellationTokenSource();
        _pipClickReaction = action;
        _ = PlayPipClickAsync(reaction, pointer, interrupted, action);
    }

    private async Task PlayPipClickAsync(PipReaction reaction, Point pointer, PipSkit? interrupted, CancellationTokenSource action)
    {
        bool motion = SystemParameters.ClientAreaAnimation;
        double duration = reaction switch
        {
            PipReaction.Shield => 4,
            PipReaction.Spin => .62,
            PipReaction.Spill => .68,
            PipReaction.Choke => .75,
            PipReaction.Glitch => .4,
            _ => .4
        };
        int count = !motion ? 0 : reaction switch
        {
            PipReaction.Glitch => 4,
            PipReaction.Choke => 8,
            PipReaction.Spill => Random.Shared.Next(6, 11),
            _ => 0
        };
        var particles = new MascotObjectPool<Ellipse>(count, index =>
        {
            var dot = new Ellipse
            {
                Width = index % 2 == 0 ? 2.4 : 1.6, Height = 2,
                Fill = reaction switch
                {
                    PipReaction.Glitch => PipBlueAntenna,
                    PipReaction.Spill => PipYellowAntenna,
                    _ => PipScreenInk
                }
            };
            PipClickEffects.Children.Add(dot);
            return dot;
        });

        var wipe = new Line { X1 = 63, Y1 = 66, X2 = 56, Y2 = 47,
            Stroke = PipScreenInk, StrokeThickness = 4, StrokeEndLineCap = PenLineCap.Round };
        if (reaction == PipReaction.Spill) PipClickEffects.Children.Add(wipe);
        Canvas? dropped = interrupted.HasValue && reaction == PipReaction.Choke && motion
            ? (Canvas)MakePipProp(interrupted.Value) : null;
        Point grip = _pipGripPosition;
        if (dropped != null) PipClickEffects.Children.Add(dropped);
        double away = pointer.X < 48 ? 1 : -1;
        try
        {
            await RenderPipeline.PlayAsync(duration, time =>
            {
                double recoil = motion && time < .35
                    ? Math.Exp(-12 * time) * Math.Cos(26 * time) * (1 - SkitEngine.Ease(time / .35)) : 0;
                PipClickScale.ScaleX = 1 + .15 * recoil;
                PipClickScale.ScaleY = 1 - .15 * recoil;
                if (reaction == PipReaction.Shield && motion) PipClickScale.ScaleX = Math.Cos(Math.PI * SkitEngine.Ease(time / .27));
                PipClickTurn.Angle = !motion ? 0 : reaction == PipReaction.Spin
                    ? 360 * SkitEngine.Ease(time / .62) : 6 * away * recoil;
                PipClickShake.X = motion && reaction == PipReaction.Vibrate ? 3 * Math.Sin(time * Math.Tau * 30) : 0;
                PipAntenna.Fill = reaction switch
                {
                    PipReaction.Glitch => PipBlueAntenna,
                    PipReaction.Annoyed or PipReaction.Shield => PipYellowAntenna,
                    PipReaction.Vibrate when (int)(time * 18) % 2 == 0 => PipOrangeAntenna,
                    _ => PipNormalAntenna
                };
                PipFaceDisplay.Background = reaction == PipReaction.Shield ? PipVisor : PipDisplayBackground;
                ShowPipDisplay(reaction switch
                {
                    PipReaction.Glitch => PipBinary[(int)(time * 16) % PipBinary.Length],
                    PipReaction.Annoyed or PipReaction.Vibrate => ">_>",
                    PipReaction.Shield => "▰▰",
                    PipReaction.Spin => "@_@",
                    PipReaction.Choke => ">_<",
                    PipReaction.Spill => "o_O",
                    PipReaction.Startle => "O_o",
                    _ => null
                }, time);

                for (int i = 0; i < particles.Items.Length; i++)
                {
                    var dot = particles.Items[i];
                    bool spark = reaction == PipReaction.Glitch;
                    bool spill = reaction == PipReaction.Spill;
                    double speed = 16 + i * 3;
                    double direction = i * 2.399;
                    Canvas.SetLeft(dot, (spark ? 56 : 48) + Math.Cos(direction) * time * speed);
                    Canvas.SetTop(dot, Math.Min(83, (spark ? 10 : 47) + Math.Sin(direction) * time * speed +
                        (spill ? 200 : 32) * time * time));
                    dot.Opacity = 1 - SkitEngine.Unit(time / duration);
                }

                if (reaction == PipReaction.Spill)
                {
                    wipe.X2 = motion ? 56 - 17 * Math.Sin(Math.PI * SkitEngine.Unit(time / .5)) : 48;
                    wipe.Opacity = time <= .5 ? 1 : 0;
                }

                if (dropped != null)
                {
                    Canvas.SetLeft(dropped, grip.X - 12 + away * time * 10);
                    Canvas.SetTop(dropped, Math.Min(69, grip.Y - 14 + 300 * time * time));
                    dropped.Opacity = 1 - SkitEngine.Ease((time - .5) / .25);
                }
            }, action.Token);
            if (dropped != null) _pipEngine.PropDisposed();
        }
        catch (OperationCanceledException) when (action.IsCancellationRequested) { }
        finally
        {
            if (ReferenceEquals(_pipClickReaction, action))
            {
                _pipClickReaction = null;
                ResetPipClickEffects();
            }
            action.Dispose();
        }
    }

    private void ShowPipDisplay(string? expression, double time)
    {
        if (expression == null && _pipFaceMode == 0)
        {
            PipFaceDisplay.Visibility = Visibility.Collapsed;
            return;
        }

        PipFaceDisplay.Visibility = Visibility.Visible;
        PipFaceText.Foreground = expression == null ? PipMatrixInk : PipScreenInk;
        PipFaceText.FontSize = expression == null && _pipFaceMode == 1 ? 8 : 10;
        PipFaceText.Text = expression ?? (_pipFaceMode == 1
            ? PipMatrix[(int)(time * 8) % PipMatrix.Length] : ">_");
        PipFaceText.Opacity = expression == null && _pipFaceMode == 2 && SystemParameters.ClientAreaAnimation
            ? .65 + .35 * Math.Cos(time * Math.Tau * 1.3) : 1;
    }

    private void StopPipClicks()
    {
        var old = _pipClickReaction;
        _pipClickReaction = null;
        old?.Cancel();
        ResetPipClickEffects();
    }

    private void ResetPipClickEffects()
    {
        if (PipClickEffects == null) return;
        PipClickEffects.Children.Clear();
        PipClickScale.ScaleX = PipClickScale.ScaleY = 1;
        PipClickTurn.Angle = PipClickShake.X = 0;
        PipAntenna.Fill = PipNormalAntenna;
        PipFaceDisplay.Background = PipDisplayBackground;
        ShowPipDisplay(null, 0);
    }

    private static Brush MakeFrozenPipBrush(string color)
    {
        var brush = PipBrush(color);
        brush.Freeze();
        return brush;
    }
}
