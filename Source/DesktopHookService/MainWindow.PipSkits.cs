using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using DesktopHookService.UI.Mascot;

namespace DesktopHookService;

public partial class MainWindow
{
    private enum PipSkit { Cigarette, Beer, Shot, Vape, Cartridge, Energy }

    private CancellationTokenSource? _pipSkits;
    private PipSkit _requestedPipSkit;
    private int _requestedPipRepeats;
    private static readonly string[] PipAnimationNames = Enum.GetNames<PipSkit>()
        .Select(name => name.ToLowerInvariant()).ToArray();

    private static string ConsoleRobotHelp() =>
        "Usage: robot <animation> [count]\nAnimations: " + string.Join(", ", PipAnimationNames) +
        "\nExample: robot energy 3";

    private string ConsoleRobot(string[] args)
    {
        string name = args[0].ToLowerInvariant();
        if (!PipAnimationNames.Contains(name) || !Enum.TryParse<PipSkit>(name, true, out var skit))
            return "Unknown animation. Type robot help.";
        int count = 1;
        if (args.Length == 2 && (!int.TryParse(args[1], out count) || count < 1))
            return "Count must be a positive whole number.";
        if (_pipSkits == null || !PipArea.IsVisible)
            return "Show Pip on the welcome screen or in the History sidebar first.";
        _requestedPipSkit = skit;
        _requestedPipRepeats = count;
        return $"Queued {name} ×{count} for Pip.";
    }

    private void StartPipSkits()
    {
        if (PipProps == null) return;
        _pipSkits = new CancellationTokenSource();
        _ = PlayPipSkitsAsync(_pipSkits.Token);
    }

    private void StopPipSkits()
    {
        _pipSkits?.Cancel();
        _pipSkits?.Dispose();
        _pipSkits = null;
        _requestedPipRepeats = 0;
        ResetPipProps();
    }

    private async Task PlayPipSkitsAsync(CancellationToken token)
    {
        try
        {
            bool first = true;
            while (true)
            {
                var order = Enum.GetValues<PipSkit>();
                Random.Shared.Shuffle(order.AsSpan());
                for (int index = 0; index < order.Length || _requestedPipRepeats > 0;)
                {
                    await Task.Delay(_requestedPipRepeats > 0 ? 150 : first ? 600 : Random.Shared.Next(1200, 2501), token);
                    first = false;
                    while (_pipClickReaction != null) await Task.Delay(150, token);
                    if (index >= order.Length && _requestedPipRepeats == 0) break;
                    PipSkit skit;
                    if (_requestedPipRepeats > 0)
                    {
                        skit = _requestedPipSkit;
                        _requestedPipRepeats--;
                    }
                    else
                    {
                        skit = order[index++];
                    }
                    using var action = CancellationTokenSource.CreateLinkedTokenSource(token);
                    _pipAction = action;
                    _pipActiveSkit = skit;
                    try { await PlayPipSkitAsync(skit, action.Token); }
                    catch (OperationCanceledException) when (action.IsCancellationRequested) { }
                    finally
                    {
                        if (ReferenceEquals(_pipAction, action))
                        {
                            _pipAction = null;
                            _pipActiveSkit = null;
                        }
                    }
                    token.ThrowIfCancellationRequested();
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
    }

    private async Task PlayPipSkitAsync(PipSkit skit, CancellationToken token)
    {
        var prop = (Canvas)MakePipProp(skit);
        bool drinks = skit is PipSkit.Beer or PipSkit.Shot or PipSkit.Energy;
        var scene = new Canvas { Width = 96, Height = 88 };
        var arm = new Line
        {
            X1 = 63, Y1 = 65, X2 = 78, Y2 = 67,
            Stroke = PipBrush("#8293D7"), StrokeThickness = 7,
            StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round
        };
        var grip = new Canvas();
        var hand = new Ellipse { Width = 9, Height = 8, Fill = PipBrush("#C5D0FA"), Stroke = PipBrush("#7D8ECF"), StrokeThickness = 1 };
        Canvas.SetLeft(hand, -4.5);
        Canvas.SetTop(hand, -3);
        Canvas.SetLeft(prop, skit == PipSkit.Cigarette ? -16 : -12);
        Canvas.SetTop(prop, drinks ? -11 : -14);
        var tilt = new RotateTransform(0, 12, 14);
        prop.RenderTransform = tilt;
        grip.Children.Add(prop);
        grip.Children.Add(hand);
        var move = new TranslateTransform(78, 67);
        grip.RenderTransform = move;
        scene.Children.Add(arm);
        scene.Children.Add(grip);
        PipProps.Children.Add(scene);

        bool motion = SystemParameters.ClientAreaAnimation;
        double release = SkitEngine.Raise + (drinks ? 1.35 : 1.1);
        bool cigarette = skit == PipSkit.Cigarette;
        bool multiPuff = motion && skit is (PipSkit.Cigarette or PipSkit.Vape);
        int puffCount = multiPuff ? Random.Shared.Next(3, 5) : 1;
        if (multiPuff) release = puffCount * MascotSkitEngine.Cycle;
        double flick = release + .15;
        double flickVelocity = Random.Shared.Next(80, 121);
        int executedPuffs = 0;
        bool disposed = false, drinkApplied = false;
        double emit = release + (skit is PipSkit.Vape or PipSkit.Cartridge ? .33 : .08);
        double duration = release + (skit == PipSkit.Cartridge ? SkitEngine.SmileHold + SkitEngine.FaceRecovery : 2.25);
        if (multiPuff && cigarette) duration = flick + 4;
        var face = new SolidColorBrush(Color.FromRgb(38, 45, 84));
        var chest = new SolidColorBrush(Color.FromRgb(213, 223, 255));
        var eyes = new SolidColorBrush(Color.FromRgb(213, 249, 255));
        PipFaceplate.Fill = face;
        PipChest.Stroke = chest;
        PipLeftEye.Fill = PipRightEye.Fill = eyes;
        var smile = new ScaleTransform(1, 1, 48, 46);
        PipSmile.RenderTransform = smile;
        var leanScale = new ScaleTransform(1, 1, 48, 77);
        scene.RenderTransformOrigin = new Point(.5, .8);
        var glow = new RadialGradientBrush(Colors.OrangeRed, Colors.Transparent);
        var ember = new Ellipse { Width = 8, Height = 8, Fill = glow, Opacity = 0 };
        Canvas.SetLeft(ember, -3);
        Canvas.SetTop(ember, 8);
        const double paperBase = 14, paperLength = 14, ground = 83;
        double currentPaperLength = 1;
        var paper = new Rectangle { Width = paperLength, Height = 4, Fill = PipBrush("#ECE4D8") };
        var coal = new Rectangle { Width = 2, Height = 4, Fill = PipBrush("#FF8058") };
        var butt = new Rectangle { Width = 8, Height = 4, RadiusX = 1, RadiusY = 1, Fill = PipBrush("#B77A46"),
            Stroke = PipBrush("#DCC3A9"), StrokeThickness = .65, Opacity = 0 };
        var spin = new RotateTransform(0, 4, 2);
        butt.RenderTransform = spin;
        var thumb = new Ellipse { Width = 5, Height = 3, Fill = hand.Fill, Opacity = 0 };
        grip.Children.Add(thumb);

        if (cigarette)
        {
            Canvas.SetTop(paper, 10);
            Canvas.SetTop(coal, 10);
            prop.Children.Insert(0, paper);
            prop.Children.Add(coal);
            prop.Children.Add(ember);
        }

        // Separate cloud banks allow puffs to overlap without replacing earlier particles.
        var clouds = new MascotObjectPool<ParticleSystem>(multiPuff ? puffCount : 0, index =>
        {
            int density = (int)Math.Round((cigarette ? 7 : 12) * Math.Pow(1.2, index));
            return new ParticleSystem(scene, density, cigarette ? Color.FromRgb(164, 174, 193) :
                Color.FromRgb(226, 232, 247), bubbles: false, lingering: true);
        });
        var ash = new MascotObjectPool<Ellipse>(multiPuff && cigarette ? puffCount * 2 : 0, index =>
        {
            var fleck = new Ellipse { Width = index % 2 == 0 ? 1.8 : 1.2, Height = 1.4, Fill = PipBrush("#989294"), Opacity = 0 };
            scene.Children.Add(fleck);
            return fleck;
        });
        int ashExtras = Random.Shared.Next(1 << puffCount);
        var projectile = new MascotObjectPool<Rectangle>(multiPuff && cigarette ? 1 : 0, _ => butt);
        if (projectile.Items.Length != 0) scene.Children.Add(projectile.Items[0]);
        ParticleSystem? smolder = multiPuff && cigarette ? new ParticleSystem(scene, 7,
            Color.FromRgb(171, 181, 197), bubbles: false, tight: true) : null;
        RotateTransform? fluid = null;
        ParticleSystem? particles = null;
        if (skit is PipSkit.Beer or PipSkit.Shot)
        {
            var glass = new Canvas { Clip = Geometry.Parse(skit == PipSkit.Beer
                ? "M 3,7 H 17 L 16,22 H 5 Z" : "M 5,7 H 18 L 15,21 H 9 Z") };
            var liquid = new Canvas();
            fluid = new RotateTransform(0, 12, 14);
            liquid.RenderTransform = fluid;
            var fill = new Rectangle { Width = 33, Height = 23, Fill = PipBrush(skit == PipSkit.Beer ? "#E29A35" : "#BF7640") };
            Canvas.SetLeft(fill, -5);
            Canvas.SetTop(fill, skit == PipSkit.Beer ? 10 : 14);
            liquid.Children.Add(fill);
            var rim = new Ellipse { Width = 28, Height = 2, Fill = PipBrush(skit == PipSkit.Beer ? "#FFF1D1" : "#DEAE74") };
            Canvas.SetLeft(rim, -2);
            Canvas.SetTop(rim, skit == PipSkit.Beer ? 9 : 13);
            liquid.Children.Add(rim);
            if (skit == PipSkit.Beer) particles = new ParticleSystem(liquid, 4, Color.FromRgb(255, 224, 141), bubbles: true);
            glass.Children.Add(liquid);
            ((Canvas)prop).Children.Add(glass);
        }
        else if (!multiPuff && skit is (PipSkit.Cigarette or PipSkit.Vape or PipSkit.Cartridge))
            particles = new ParticleSystem(scene, skit == PipSkit.Cigarette ? 3 : 8,
                skit == PipSkit.Cigarette ? Color.FromRgb(164, 174, 193) : Color.FromRgb(226, 232, 247), bubbles: false);
        var reflection = new Rectangle { Width = 1.4, Height = 11, Fill = Brushes.White, Opacity = 0 };
        if (skit == PipSkit.Cartridge)
        {
            Canvas.SetTop(reflection, 5);
            ((Canvas)prop).Children.Add(reflection);
        }
        PipProps.RenderTransform = leanScale;

        try
        {
            await RenderPipeline.PlayAsync(duration, time =>
            {
                double reach = SkitEngine.Reach(time, release, .075, motion);
                double hold = SkitEngine.Ease((time - SkitEngine.Raise) / .32) *
                    (1 - SkitEngine.Ease((time - release) / .35));
                if (multiPuff)
                {
                    reach = MascotSkitEngine.PuffReach(time, puffCount);
                    double phase = time % MascotSkitEngine.Cycle;
                    hold = time < release ? SkitEngine.Ease((phase - .51) / .16) *
                        (1 - SkitEngine.Ease((phase - 1.27) / .22)) : 0;
                }
                double tremor = motion ? Math.Sin(time * 16) * .22 * hold : 0;
                double x = 78 + ((skit == PipSkit.Cigarette ? 61 : 54) - 78) * reach + tremor;
                double y = 67 + ((drinks ? 52 : 56) - 67) * reach;
                if (multiPuff && cigarette && time >= release)
                {
                    double flickPose = SkitEngine.Ease((time - release) / .15) *
                        (1 - SkitEngine.Ease((time - flick) / .32));
                    x += 8 * flickPose;
                    y -= 3 * flickPose;
                    Canvas.SetLeft(thumb, 2 + flickPose * 4);
                    Canvas.SetTop(thumb, -2 - flickPose * 2);
                    thumb.Opacity = flickPose;
                }

                int reached = multiPuff
                    ? Math.Clamp((int)Math.Floor((time - 1.3) / MascotSkitEngine.Cycle) + 1, 0, puffCount)
                    : time >= release && skit is (PipSkit.Cigarette or PipSkit.Vape) ? 1 : 0;
                while (executedPuffs < reached) _pipEngine.PuffExecuted(++executedPuffs);
                if (!drinkApplied && time >= release && skit is (PipSkit.Beer or PipSkit.Shot))
                {
                    drinkApplied = true;
                    _pipStatus.Drink();
                }

                if (cigarette)
                {
                    currentPaperLength = Math.Max(0, 1 - reached / (double)puffCount);
                    double tipX = paperBase - paperLength * currentPaperLength;
                    paper.Width = paperLength * currentPaperLength;
                    Canvas.SetLeft(paper, tipX);
                    Canvas.SetLeft(coal, tipX - 1);
                    Canvas.SetLeft(ember, tipX - 4);
                    prop.Opacity = multiPuff && time >= flick ? 0 : 1;
                }
                for (int puff = 0; puff < clouds.Items.Length; puff++)
                {
                    double age = time - (puff * MascotSkitEngine.Cycle + 1.3);
                    clouds.Items[puff].Update(age, 48, 44, motion);
                    if (!cigarette) continue;
                    for (int fleck = 0; fleck < 2; fleck++)
                    {
                        var grain = ash.Items[puff * 2 + fleck];
                        double ashAge = age - fleck * .05;
                        if (ashAge < 0 || ashAge > .7 || (fleck == 1 && (ashExtras & (1 << puff)) == 0))
                        { grain.Opacity = 0; continue; }

                        double tipX = 61 - 16 + paperBase - paperLength * (1 - (puff + 1) / (double)puffCount);
                        Canvas.SetLeft(grain, tipX + (fleck == 0 ? -6 : 5) * ashAge);
                        Canvas.SetTop(grain, 52 + 60 * ashAge * ashAge);
                        grain.Opacity = 1 - ashAge / .7;
                    }
                }
                if (projectile.Items.Length != 0 && time >= flick)
                {
                    double elapsed = time - flick;
                    var flight = MascotSkitEngine.Flight(elapsed, 62, ground - 2);
                    double rest = elapsed - flight.Flight;
                    double landingX = 80 + flickVelocity * flight.Flight;
                    double displayX = landingX;
                    Canvas.SetLeft(butt, displayX);
                    Canvas.SetTop(butt, flight.Y);
                    spin.Angle = flight.Resting ? 0 : 720 * elapsed;
                    butt.Opacity = 1 - SkitEngine.Unit(rest - 1.5);
                    if (flight.Resting && rest < 1.5) smolder?.Update(rest, displayX + 1, ground - 2, motion);
                    if (!disposed && butt.Opacity == 0) { disposed = true; _pipEngine.PropDisposed(); }
                }

                _pipGripPosition = new Point(x, y);
                arm.X2 = move.X = x;
                arm.Y2 = move.Y = y;
                double tip = SkitEngine.Ease((time - SkitEngine.Raise) / (skit == PipSkit.Shot ? .21 : .52)) *
                    (1 - SkitEngine.Ease((time - release) / .6));
                tilt.Angle = drinks ? (skit == PipSkit.Shot ? -61 : -43) * tip : 0;
                if (fluid != null) fluid.Angle = -tilt.Angle +
                    (motion ? 11 * SkitEngine.Ring(time - release, 4, 17) : 0);
                if (skit == PipSkit.Beer) particles?.Update(time % 1.6, 11, 19, motion);
                else particles?.Update(time - emit, 48, 44, motion);

                double hops = 0;
                if (motion && skit == PipSkit.Energy)
                {
                    double t = time - release;
                    for (int hop = 0; hop < 3; hop++)
                    {
                        double phase = (t - hop * .26) / .26;
                        if (phase is > 0 and < 1) hops += (6 - hop * 1.65) * Math.Sin(phase * Math.PI);
                    }
                }
                PipLean.Y = motion ? -2.8 * reach - hops : 0;
                PipSkitTilt.Angle = motion ? (drinks ? 4 : -3) * reach : 0;
                leanScale.ScaleY = 1 + hops * .007;
                double pulse = .62 + .38 * Math.Sin(time * 9) * Math.Sin(time * 9);
                ember.Opacity = skit == PipSkit.Cigarette ? .17 + hold * pulse * .83 : 0;
                if (skit == PipSkit.Cartridge)
                {
                    Canvas.SetLeft(reflection, 9.5 + 2.2 * reach);
                    reflection.Opacity = .26 + .42 * hold;
                }

                double cloud = SkitEngine.Ease((time - emit) / .2) * (1 - SkitEngine.Ease((time - emit - .2) / .9));
                double warmth = skit switch
                {
                    PipSkit.Cigarette => hold * pulse * .75,
                    PipSkit.Energy => hold * .75,
                    PipSkit.Vape => cloud * .55,
                    PipSkit.Cartridge => SkitEngine.Ease((time - emit) / .44) * (1 - SkitEngine.Ease((time - release - SkitEngine.SmileHold) / SkitEngine.FaceRecovery)),
                    _ => 0
                };
                Color light = skit switch
                {
                    PipSkit.Cigarette => Color.FromRgb(255, 125, 64),
                    PipSkit.Cartridge => Color.FromRgb(255, 85, 119),
                    PipSkit.Energy => Color.FromRgb(147, 234, 49),
                    _ => Color.FromRgb(231, 242, 255)
                };
                face.Color = Blend(Color.FromRgb(38, 45, 84), light, warmth * .27);
                chest.Color = Blend(Color.FromRgb(213, 223, 255), light, warmth * .55);
                eyes.Color = Blend(Color.FromRgb(213, 249, 255), light, warmth * (skit == PipSkit.Cartridge ? 1 : .48));
                smile.ScaleX = 1 + (skit == PipSkit.Cartridge ? .93 * warmth +
                    (motion ? .19 * SkitEngine.Ring(time - emit, 4, 17) : 0) : 0);
                smile.ScaleY = skit == PipSkit.Cartridge ? smile.ScaleX : 1;
                grip.Opacity = arm.Opacity = 1 - SkitEngine.Ease((time - release - SkitEngine.Lower) / .28);
            }, token);
        }
        finally
        {
            if (!token.IsCancellationRequested) ResetPipProps();
        }
    }

    private static Color Blend(Color from, Color to, double amount) => Color.FromRgb(
        (byte)(from.R + (to.R - from.R) * amount), (byte)(from.G + (to.G - from.G) * amount),
        (byte)(from.B + (to.B - from.B) * amount));

    private static FrameworkElement MakePipProp(PipSkit skit)
    {
        var art = new Canvas { Width = 24, Height = 25 };

        void Shape(string color, string outline) => art.Children.Add(new Path
            { Fill = PipBrush(color), Data = Geometry.Parse(outline) });

        switch (skit)
        {
            case PipSkit.Cigarette:
                Shape("#B77A46", "M 14,10 H 20 V 14 H 14 Z");
                break;
            case PipSkit.Beer:
                Shape("#B4CAD9", "M 16,7 H 20 Q 23,7 23,10 V 15 Q 23,18 20,18 H 16 V 16 H 20 V 9 H 16 Z");
                Shape("#C7D9E5", "M 2,6 H 18 L 17,22 Q 17,24 14,24 H 6 Q 3,24 3,22 Z");
                Shape("#E29A35", "M 4,9 H 16 L 15,21 H 5 Z");
                Shape("#FFF1D1", "M 2,6 Q 2,2 6,3 Q 9,0 12,3 Q 17,1 19,5 L 18,9 H 2 Z");
                Shape("#FBD78A", "M 6,11 H 7 V 20 H 6 Z M 13,12 H 14 V 18 H 13 Z");
                break;
            case PipSkit.Shot:
                Shape("#C7D5E4", "M 4,6 H 19 L 16,21 Q 16,23 14,23 H 9 Q 7,23 7,21 Z");
                Shape("#BF7640", "M 7,12 H 16 L 15,20 H 9 Z");
                Shape("#F0E8DC", "M 4,6 Q 12,3 19,6 Q 12,8 4,6 Z M 8,21 H 15 L 14,22 H 9 Z");
                break;
            case PipSkit.Vape:
                Shape("#223143", "M 8,3 Q 8,1 10,1 H 14 Q 16,1 16,3 V 8 H 8 Z");
                Shape("#3A91AC", "M 6,7 Q 6,5 8,5 H 16 Q 18,5 18,7 V 22 Q 18,24 16,24 H 8 Q 6,24 6,22 Z");
                Shape("#88D3E5", "M 8,7 H 10 V 21 H 8 Z M 13,19 H 16 V 21 H 13 Z");
                break;
            case PipSkit.Cartridge:
                Shape("#2C2B3D", "M 9,0 H 15 L 16,5 H 8 Z M 7,16 H 17 V 23 Q 17,25 15,25 H 9 Q 7,25 7,23 Z");
                Shape("#B6BBD2", "M 8,5 H 16 V 18 H 8 Z");
                Shape("#DA923B", "M 9,9 H 15 V 15 H 9 Z");
                Shape("#F5D7A7", "M 10,6 H 11 V 15 H 10 Z");
                break;
            case PipSkit.Energy:
                Shape("#15181A", "M 6,2 H 18 L 20,5 V 21 L 18,24 H 6 L 4,21 V 5 Z");
                Shape("#ABB4B7", "M 6,1 H 18 L 19,3 H 5 Z M 5,22 H 19 L 18,24 H 6 Z");
                Shape("#3E4745", "M 5,5 H 7 V 21 H 5 Z");
                Shape("#A2EA35", "M 8,7 L 11,6 L 10,10 L 10,16 L 8,18 Z M 12,6 L 15,6 L 13,11 L 13,16 L 11,17 Z M 16,7 L 18,8 L 16,11 L 16,16 L 14,17 Z");
                break;
        }

        return art;
    }

    private void ResetPipProps()
    {
        if (PipProps == null) return;
        PipProps.Children.Clear();
        PipProps.RenderTransform = Transform.Identity;
        if (PipSkitTilt != null) PipSkitTilt.Angle = 0;
        if (PipLean != null) PipLean.Y = 0;
        if (PipFaceplate == null || PipChest == null || PipSmile == null || PipLeftEye == null || PipRightEye == null) return;
        Canvas.SetTop(PipFaceplate, 28);
        PipFaceplate.Fill = PipBrush("#262D54");
        PipChest.Stroke = PipBrush("#D5DFFF");
        PipLeftEye.Fill = PipRightEye.Fill = PipBrush("#D5F9FF");
        PipSmile.RenderTransform = Transform.Identity;
    }

    private static SolidColorBrush PipBrush(string color) => (SolidColorBrush)new BrushConverter().ConvertFromString(color)!;
}
