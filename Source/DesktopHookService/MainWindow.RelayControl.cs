using System.IO;
using System.Windows;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class MainWindow
{
    private string? _activeStopId;

    private async void StopRequest_Click(object sender, RoutedEventArgs e)
    {
        if (_activeStopId is not string id) return;
        StopRequestButton.IsEnabled = false;
        StopRequestButton.Content = "Stopping…";
        try
        {
            await Relay.RequestCancellationAsync(id);
            await Task.Delay(TimeSpan.FromSeconds(8));
            // An older server may never acknowledge this marker.
            if (_activeStopId == id)
            {
                relayCancellation?.Cancel();
                HintText.Text = "Stopped waiting. HomeServer did not confirm cancellation.";
            }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
        {
            if (_activeStopId != id) return;
            HintText.Text = "Couldn't request cancellation: " + error.Message;
            StopRequestButton.Content = "Stop";
            StopRequestButton.IsEnabled = true;
        }
    }
}
