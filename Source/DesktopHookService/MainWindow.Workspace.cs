using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class MainWindow
{
    private readonly HotkeyManager hotkeys = new();
    private void LoadHotkeys()
    {
        if (!RegisterHotkeys(settings.Hotkeys))
            HintText.Text = "A shortcut is unavailable. Open Settings → Hotkeys to change it.";
    }

    private bool RegisterHotkeys(string[] values) =>
        hotkeys.Register(this, values, [ToggleFocus, () => _ = SnipAsync(), () => _ = PanicFlushAsync(), () => _ = SendClipboardPromptAsync()]);

    private void DisposeHotkeys() => hotkeys.Dispose();

    private void SettingsClick(object sender, RoutedEventArgs e)
    {
        var window = new SettingsWindow(settings, ApplySettings, DisposeHotkeys, ApplyHotkeys) { Owner = this };
        ShowAnimatedDialog(window);
    }

    private bool ApplyHotkeys(string[] proposed)
    {
        if (RegisterHotkeys(proposed))
        {
            settings.Hotkeys = proposed;
            return true;
        }
        RegisterHotkeys(settings.Hotkeys);
        return false;
    }

    private void ShowAnimatedDialog(Window window)
    {
        window.Loaded += (_, _) =>
        {
            window.BeginAnimation(OpacityProperty, Fade(0, 1, 160));
        };
        bool allowClose = false;
        window.Closing += (_, args) =>
        {
            if (allowClose || !window.IsVisible) return;
            args.Cancel = true;
            var fade = Fade(window.Opacity, 0, 120);
            fade.Completed += (_, _) => { allowClose = true; window.Close(); };
            window.BeginAnimation(OpacityProperty, fade);
        };
        window.ShowDialog();
    }

    private bool panicRunning;
    private CancellationTokenSource? relayCancellation;
    private Task<RelayResponse>? activeRelay;
    private readonly HashSet<string> sessionRequests = new();

    private async Task PanicFlushAsync()
    {
        if (panicRunning) return;
        panicRunning = true;
        bool deletePayloads = settings.DeletePayloads;
        bool close = settings.CloseOnPanic;
        var failures = new List<string>();
        try
        {
            InputBox.Clear();
            clips.Clear();
            ClearAttachments();
            if (settings.ClearHistory)
            {
                try { _history.Clear(); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex.Message); }
            }

            if (deletePayloads || close)
            {
                relayCancellation?.Cancel();
                if (deletePayloads && activeRelay is { } pending)
                {
                    try { await pending; }
                    catch (Exception ex) when (ex is OperationCanceledException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }
                }
            }
            if (deletePayloads)
            {
                foreach (string id in sessionRequests.ToArray())
                {
                    string incoming = Path.Combine(AppPaths.InDir, $"request_{id}.json");
                    string outgoing = Path.Combine(AppPaths.OutDir, $"response_{id}");
                    foreach (string file in new[] { incoming, incoming + ".tmp", outgoing + ".json", outgoing + ".stream" })
                    {
                        try { File.Delete(file); }
                        catch (DirectoryNotFoundException) { }
                        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { failures.Add(ex.Message); }
                    }
                }
            }
            HintText.Text = failures.Count == 0 ? "Panic Flush completed." : "Panic Flush could not remove every file: " + failures[0];
        }
        finally
        {
            panicRunning = false;
            if (close) { exitRequested = true; Close(); }
        }
    }

    private void ScratchNew(object sender, RoutedEventArgs e)
    {
        if (Scratch.Text.Length == 0 || MessageBox.Show(this, "Clear the scratchpad?", "New note", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
            Scratch.Clear();
    }

    private void ScratchSave(object sender, RoutedEventArgs e)
    {
        var dialog = new Microsoft.Win32.SaveFileDialog { Filter = "Text file|*.txt", FileName = "Note.txt" };
        if (dialog.ShowDialog(this) != true) return;
        try { File.WriteAllText(dialog.FileName, Scratch.Text); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { MessageBox.Show(this, ex.Message); }
    }

    private void ScratchWrap(object sender, RoutedEventArgs e) =>
        Scratch.TextWrapping = ((MenuItem)sender).IsChecked ? TextWrapping.Wrap : TextWrapping.NoWrap;

    private void ScratchChanged(object sender, TextChangedEventArgs e)
    {
        if (ScratchStatus != null) ScratchStatus.Text = $"{((TextBox)sender).Text.Length} characters · Plain text";
    }

    private static DoubleAnimation Fade(double from, double to, int milliseconds) =>
        new(from, to, TimeSpan.FromMilliseconds(milliseconds));

    private void SidebarClick(object sender, RoutedEventArgs e)
    {
        var column = ((Grid)ChatSidebarBorder.Parent).ColumnDefinitions[0];
        if (ChatSidebarBorder.Visibility == Visibility.Visible)
        {
            ChatSidebarBorder.Visibility = Visibility.Collapsed;
            column.Width = new GridLength(0);
        }
        else
        {
            column.Width = new GridLength(270);
            ChatSidebarBorder.Visibility = Visibility.Visible;
            var shift = new TranslateTransform();
            ChatSidebar.RenderTransform = shift;
            shift.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(-40, 0, TimeSpan.FromMilliseconds(180)));
            ChatSidebar.BeginAnimation(OpacityProperty, Fade(0, 1, 180));
        }
    }

    private void LatestClick(object sender, RoutedEventArgs e)
    {
        _followTyping = true;
        _latestPending = false;
        MessagesScroll.ScrollToEnd();
        UpdateLatestBadge();
    }

    private void FilesClick(object sender, RoutedEventArgs e) =>
        ShowAnimatedDialog(new FileBrowserWindow(CurrentProject?.Folder) { Owner = this });
}
