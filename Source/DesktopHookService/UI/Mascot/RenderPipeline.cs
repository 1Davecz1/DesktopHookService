using System.Diagnostics;
using System.Windows.Media;

namespace DesktopHookService.UI.Mascot;

internal static class RenderPipeline
{
    internal static async Task PlayAsync(double seconds, Action<double> draw, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var finished = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        long started = Stopwatch.GetTimestamp();
        void Frame(object? sender, EventArgs e)
        {
            if (token.IsCancellationRequested || finished.Task.IsCompleted) return;
            double elapsed = Stopwatch.GetElapsedTime(started).TotalSeconds;
            try
            {
                draw(Math.Min(elapsed, seconds));
                if (elapsed >= seconds) finished.TrySetResult(true);
            }
            catch (Exception error) { finished.TrySetException(error); }
        }

        CompositionTarget.Rendering += Frame;
        try { draw(0); await finished.Task.WaitAsync(token); }
        finally { CompositionTarget.Rendering -= Frame; }
    }
}
