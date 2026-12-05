using System.Windows;
using DesktopHookService.Controls;
using DesktopHookService.Services;

namespace DesktopHookService;

// Warnings taken from HomeServer's heartbeat: missing login, used-up quota, mismatched encryption keys.
public partial class MainWindow
{
    private const string WarningTitle = "HomeServer needs attention";
    private string _shownWarning = "";

    private void ShowServerWarnings(Heartbeat? heartbeat)
    {
        var problems = new List<string>();
        if (RelayCrypto.Mismatch(heartbeat) is { } mismatch) problems.Add(mismatch);
        foreach (var engine in new[] { heartbeat?.Diagnostics?.Claude, heartbeat?.Diagnostics?.Codex })
            if (engine is { Ok: false }) problems.Add(engine.Message);
        string warning = string.Join(Environment.NewLine, problems);

        // Each warning is shown once (closing it keeps it closed), and not while an answer is on its way.
        if (warning == _shownWarning || _busy) return;
        // Take our own banner down when the problem is gone, but never one about a failed message.
        if (warning.Length == 0 && AlertTitle.Text == WarningTitle) AlertBanner.Visibility = Visibility.Collapsed;
        _shownWarning = warning;
        if (warning.Length == 0) return;

        AlertBanner.Background = MessageRenderer.Brush("#4A3A12");
        AlertBanner.BorderBrush = Res("Amber");
        AlertTitle.Text = WarningTitle;
        AlertText.Text = warning;
        AlertBanner.Visibility = Visibility.Visible;
    }
}
