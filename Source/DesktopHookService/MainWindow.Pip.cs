using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace DesktopHookService;

public partial class MainWindow
{
    private bool _pipHasDraft;
    private readonly ScaleTransform _sidebarPipScale = new(1, 1);

    private void PlacePip(bool emptyChat)
    {
        EmptyHint.Visibility = emptyChat ? Visibility.Visible : Visibility.Collapsed;
        var target = emptyChat ? WelcomePipHost : SidebarPipHost;
        if (target.Child == PipArea) return;

        if (PipArea.Parent is System.Windows.Controls.Border previous) previous.Child = null;
        SidebarPipHost.Visibility = emptyChat ? Visibility.Collapsed : Visibility.Visible;
        PipArea.Width = emptyChat ? 106 : 100;
        PipArea.Height = emptyChat ? 92 : 88;
        PipArea.Margin = emptyChat ? new Thickness(0, 0, 0, 10) : new Thickness(0);
        PipArea.LayoutTransform = emptyChat ? Transform.Identity : _sidebarPipScale;
        target.Child = PipArea;
        UpdateSidebarPipScale();
    }

    private void ResizeSidebarPip(object sender, SizeChangedEventArgs e) => UpdateSidebarPipScale();

    private void UpdateSidebarPipScale()
    {
        if (SidebarPipHost?.Child != PipArea || PipArea == null) return;
        // Reserve room for saved chats at minimum height. Restore full size as the window grows.
        double scale = Math.Clamp(.52 + (ActualHeight - MinHeight) / 240, .52, 1);
        _sidebarPipScale.ScaleX = _sidebarPipScale.ScaleY = scale;
    }

    private void PipLoaded(object sender, RoutedEventArgs e) => UpdatePipVisibility(PipArea.IsVisible);

    private void PipVisibilityChanged(object sender, DependencyPropertyChangedEventArgs e) =>
        UpdatePipVisibility(e.NewValue is true);

    private void UpdatePipVisibility(bool visible)
    {
        if (PipBlink == null || (visible && _pipSkits != null)) return;
        StopPipSkits();
        StopPipClicks();
        CompositionTarget.Rendering -= RenderPipStatus;
        PipBlink.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        PipTilt.BeginAnimation(RotateTransform.AngleProperty, null);
        PipLift.BeginAnimation(TranslateTransform.YProperty, null);
        _pipHasDraft = InputBox?.Text.Length > 0;
        if (!visible || PipProps == null) return;
        StartPipSkits();
        StartPipStatus();
    }

    private readonly DesktopHookService.UI.Mascot.MascotStatusController _pipStatus = new();
    private readonly DesktopHookService.UI.Mascot.MascotSkitEngine _pipEngine = new();
    private readonly ScaleTransform _leftBlink = new(1, 1);
    private readonly ScaleTransform _rightBlink = new(1, 1);
    private long _pipStatusStarted;
    private double _lastTipsyLevel;

    private void StartPipStatus()
    {
        PipLeftEye.RenderTransform = _leftBlink;
        PipRightEye.RenderTransform = _rightBlink;
        _pipStatusStarted = System.Diagnostics.Stopwatch.GetTimestamp();
        _pipStatus.ResetHiccup(0);
        CompositionTarget.Rendering += RenderPipStatus;
    }

    private void RenderPipStatus(object? sender, EventArgs e)
    {
        double time = System.Diagnostics.Stopwatch.GetElapsedTime(_pipStatusStarted).TotalSeconds;
        if (_pipClickReaction == null && _pipFaceMode != 0) ShowPipDisplay(null, SystemParameters.ClientAreaAnimation ? time : 0);
        RenderPipDesk(time);
        double level = _pipStatus.TipsyLevel;
        if (_lastTipsyLevel != level)
        {
            _lastTipsyLevel = level;
            _pipEngine.StatusChanged(level);
        }
        bool motion = SystemParameters.ClientAreaAnimation;
        bool tipsy = motion && level > DesktopHookService.UI.Mascot.MascotStatusController.Threshold;
        double blink = time % 6;
        _leftBlink.ScaleY = motion ? PipBlinkAt(blink) : 1;
        _rightBlink.ScaleY = motion ? PipBlinkAt(blink - (tipsy ? .08 : 0)) : 1;
        PipStatusTilt.Angle = tipsy ? 4 * Math.Sin(time * Math.Tau * .4) : 0;
        double hiccup = _pipStatus.Hiccup(time, motion ? level : 0);
        bool showHiccup = tipsy && hiccup is >= 0 and < .2;
        PipHiccup.Y = showHiccup ? -3 * Math.Sin(Math.PI * hiccup / .2) : 0;
        PipHiccupEyes.Opacity = showHiccup ? 1 : 0;
        PipLeftEye.Opacity = PipRightEye.Opacity = showHiccup ? 0 : 1;
    }

    private static double PipBlinkAt(double time) =>
        1 - .88 * Math.Max(0, 1 - Math.Abs(time - 3) / .09);

    private void PipPointerChanged(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (!SystemParameters.ClientAreaAnimation || PipTilt == null || sender is not FrameworkElement area) return;
        PipTilt.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(area.IsMouseOver ? -8 : 0, TimeSpan.FromMilliseconds(190))
            { EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
    }

    private void UpdatePipDraft()
    {
        bool hasDraft = InputBox.Text.Length > 0;
        if (hasDraft && !_pipHasDraft && PipArea?.IsVisible == true && PipProps.Children.Count == 0 && SystemParameters.ClientAreaAnimation)
            PipLift.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(0, -6, TimeSpan.FromMilliseconds(145))
                { AutoReverse = true, EasingFunction = new QuadraticEase { EasingMode = EasingMode.EaseOut } });
        _pipHasDraft = hasDraft;
    }
}
