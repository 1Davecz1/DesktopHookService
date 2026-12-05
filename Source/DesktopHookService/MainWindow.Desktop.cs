using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using DesktopHookService.Services;
using Forms = System.Windows.Forms;

namespace DesktopHookService;

public partial class MainWindow
{
    private HwndSource? desktopSource;
    private Forms.NotifyIcon? tray;
    private readonly Queue<string> clips = new();
    private bool listening;
    private bool exitRequested;
    private readonly AppSettings settings = AppSettings.Load();

    private void PersistSettings()
    {
        try { settings.Save(); }
        catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        { HintText.Text = "Could not save appsettings.json."; }
    }

    private void ApplySettings()
    {
        Title = string.IsNullOrWhiteSpace(settings.CustomTitle) ? settings.TitlePreset ?? "DesktopHookService" : settings.CustomTitle;
        SetDisplayPrivacy(settings.ScreenBlackout);
        SetClipboardMonitoring(settings.CaptureClipboard);
        Opacity = 1 - Math.Clamp(settings.Transparency, 10, 90) / 100.0;
        SetPassThrough(settings.ClickThrough);
    }

    private void HideInTray()
    {
        Hide();
        ShowInTaskbar = false;
    }

    private void InitializeDesktop()
    {
        IntPtr handle = new WindowInteropHelper(this).Handle;
        if (handle == IntPtr.Zero) return;
        desktopSource = HwndSource.FromHwnd(handle);
        if (desktopSource == null) return;
        desktopSource.AddHook(DesktopMessage);
        LoadHotkeys();
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Restore DesktopHookService", null, (_, _) => Dispatcher.Invoke(RestoreDesktop));
        menu.Items.Add("Stop clipboard monitor", null, (_, _) => Dispatcher.Invoke(() => { settings.CaptureClipboard = false; SetClipboardMonitoring(false); PersistSettings(); }));
        menu.Items.Add("Exit", null, (_, _) => Dispatcher.Invoke(() => { exitRequested = true; Close(); }));
        tray = new Forms.NotifyIcon { Text = "DesktopHookService", Icon = System.Drawing.SystemIcons.Application, ContextMenuStrip = menu, Visible = true };
        tray.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.Invoke(RestoreDesktop); };
        tray.MouseDoubleClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatcher.Invoke(RestoreDesktop); };
        Closing += (_, e) => {
            if (!exitRequested && settings.MinimizeToTray) { e.Cancel = true; HideInTray(); }
        };
        StateChanged += (_, _) => {
            if (WindowState == WindowState.Minimized) {
                if (settings.MinimizeToTray) HideInTray();
            }
        };
    }

    private void DisposeDesktop()
    {
        if (desktopSource != null) {
            if (listening && desktopSource.Handle != IntPtr.Zero) RemoveClipboardFormatListener(desktopSource.Handle);
            desktopSource.RemoveHook(DesktopMessage);
        }
        DisposeHotkeys();
        if (tray != null) { tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); }
    }

    private void RestoreDesktop()
    {
        if (settings.ClickThrough) { settings.ClickThrough = false; PersistSettings(); }
        SetPassThrough(false);
        ShowInTaskbar = true;
        WindowState = WindowState.Normal;
        ShowFull();
    }

    private void ToggleFocus()
    {
        bool entering = ChatWorkspace.IsVisible;
        if (!IsVisible && !Editor.IsVisible && !CodeCover.IsVisible) { RestoreDesktop(); return; }
        if (entering && settings.BossTarget == 2) { HideInTray(); return; }
        RestoreDesktop();
        Editor.Visibility = entering && settings.BossTarget == 0 ? Visibility.Visible : Visibility.Collapsed;
        CodeCover.Visibility = entering && settings.BossTarget == 1 ? Visibility.Visible : Visibility.Collapsed;
        ChatWorkspace.Visibility = entering ? Visibility.Collapsed : Visibility.Visible;
        if (Editor.IsVisible) Scratch.Focus();
        else if (ChatWorkspace.IsVisible) InputBox.Focus();
    }

    private void FocusClick(object sender, RoutedEventArgs e) => ToggleFocus();
    private void WorkspaceClick(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.IsOpen = true;
    }
    private void TrayClick(object sender, RoutedEventArgs e) => HideInTray();
    private void SetPassThrough(bool enabled)
    {
        if (desktopSource == null || desktopSource.Handle == IntPtr.Zero) return;
        const int extendedStyle = -20, transparent = 0x20, layered = 0x80000;
        var hwnd = desktopSource.Handle;
        var style = GetWindowLong(hwnd, extendedStyle);
        SetWindowLong(hwnd, extendedStyle, enabled ? style | transparent | layered : style & ~transparent);
        Topmost = enabled;
        if (enabled) HintText.Text = "Click-through on. Click the Relay tray icon to restore.";
    }

    private void SetClipboardMonitoring(bool enabled)
    {
        if (desktopSource == null || desktopSource.Handle == IntPtr.Zero || listening == enabled) return;
        if (enabled)
        {
            listening = AddClipboardFormatListener(desktopSource.Handle);
            if (!listening) HintText.Text = "Windows could not start clipboard monitoring.";
        }
        else
        {
            RemoveClipboardFormatListener(desktopSource.Handle);
            listening = false;
            clips.Clear();
        }
        if (tray != null) tray.Text = listening ? "DesktopHookService · Clipboard monitor on" : "DesktopHookService";
    }

    private IntPtr DesktopMessage(IntPtr hwnd, int message, IntPtr w, IntPtr l, ref bool handled)
    {
        if (message != 0x031D || !listening) return IntPtr.Zero;
        // Keep copied text local until the user submits the visible draft.
        try {
            string? text = ReadClipboardPrompt();
            if (text == null || clips.Count >= 20) return IntPtr.Zero;
            clips.Enqueue(text);
            LoadNextClip();
        } catch (COMException) { HintText.Text = "Clipboard busy. Copy the text again."; }
        return IntPtr.Zero;
    }

    private static string? ReadClipboardPrompt()
    {
        if (Clipboard.ContainsData("ExcludeClipboardContentFromMonitorProcessing") || !Clipboard.ContainsText())
            return null;
        string text = Clipboard.GetText();
        return string.IsNullOrWhiteSpace(text) || text.Length > 50000 ? null : text;
    }

    private async Task SendClipboardPromptAsync()
    {
        if (_busy || panicRunning)
        {
            HintText.Text = "Wait for the current request to finish, then press the clipboard shortcut again.";
            return;
        }

        string? text;
        try { text = ReadClipboardPrompt(); }
        catch (COMException)
        {
            HintText.Text = "Clipboard busy. Try the shortcut again.";
            return;
        }
        if (text == null)
        {
            HintText.Text = "Copy shareable plain text (up to 50,000 characters), then try the shortcut again.";
            return;
        }

        await SendAsync(clipboardPrompt: text);
    }

    private void LoadNextClip()
    {
        if (!listening || clips.Count == 0) return;
        if (!_busy && InputBox.Text.Length == 0) InputBox.Text = clips.Dequeue();
        HintText.Text = $"Clipboard draft ready · {clips.Count} queued · Press Send to submit.";
    }

    [DllImport("user32")] private static extern bool AddClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32")] private static extern bool RemoveClipboardFormatListener(IntPtr hwnd);
    [DllImport("user32", EntryPoint="GetWindowLongW")] private static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32", EntryPoint="SetWindowLongW")] private static extern int SetWindowLong(IntPtr hwnd, int index, int value);
}
