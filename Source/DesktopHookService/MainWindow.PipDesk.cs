using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using DesktopHookService.Services;
using DesktopHookService.UI.Mascot;

namespace DesktopHookService;

public partial class MainWindow
{
    private long _pipErrorAt;
    private double _pipDeskChanged;
    private bool _pipWasWorking;
    private MascotState _pipState;

    private void UpdatePipDesk()
    {
        if (PipDesk != null && PipArea.IsVisible)
            RenderPipDesk(Stopwatch.GetElapsedTime(_pipStatusStarted).TotalSeconds);
    }

    private void RenderPipDesk(double time)
    {
        if (PipDesk == null) return;
        bool motion = SystemParameters.ClientAreaAnimation;
        bool working = _busy;
        if (working != _pipWasWorking)
        {
            _pipWasWorking = working;
            _pipDeskChanged = time;
        }

        bool error = _pipErrorAt != 0 && Stopwatch.GetElapsedTime(_pipErrorAt).TotalSeconds < 3.5;
        _pipState = working ? MascotState.WorkingAtDesk : _watcherState == WatcherState.Offline ? MascotState.Offline :
            error ? MascotState.ErrorState : _pipStatus.TipsyLevel > MascotStatusController.Threshold ? MascotState.Tipsy : MascotState.Idle;
        double elapsed = Math.Max(0, time - _pipDeskChanged);
        double fold = motion ? SkitEngine.Ease(elapsed / .4) : 1;
        double deskHeight = working ? fold : 1 - fold;
        PipDesk.Visibility = deskHeight > 0 ? Visibility.Visible : Visibility.Collapsed;
        PipDeskScale.ScaleY = Math.Max(.01, deskHeight);
        bool showHands = PipProps.Children.Count == 0;
        PipDeskLeft.Opacity = PipDeskRight.Opacity = showHands ? 1 : 0;
        double wave = motion && working ? Math.Sin(time * Math.Tau * 7) : 0;
        double stretch = !working && motion ? Math.Sin(Math.PI * fold) * 7 : 0;
        Canvas.SetLeft(PipDeskLeft, 32 - stretch);
        Canvas.SetLeft(PipDeskRight, 58 + stretch);
        Canvas.SetTop(PipDeskLeft, 70 + wave * 2);
        Canvas.SetTop(PipDeskRight, 70 - wave * 2);
        PipErrorArt.Visibility = _pipState == MascotState.ErrorState ? Visibility.Visible : Visibility.Collapsed;
        PipOfflineArt.Visibility = _pipState == MascotState.Offline ? Visibility.Visible : Visibility.Collapsed;
        PipErrorSpark.Opacity = motion ? .5 + .5 * Math.Sin(time * 16) : 1;
    }
}
