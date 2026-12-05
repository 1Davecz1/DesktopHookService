using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class SettingsWindow : Window
{
    private readonly AppSettings settings;
    private readonly Action apply;
    private readonly Action pauseHotkeys;
    private readonly Func<string[], bool> applyHotkeys;
    private readonly List<TextBlock> currentKeys = new();
    private int capture = -1;
    private bool ready;

    public SettingsWindow(AppSettings settings, Action apply, Action pauseHotkeys, Func<string[], bool> applyHotkeys)
    {
        this.settings = settings;
        this.apply = apply;
        this.pauseHotkeys = pauseHotkeys;
        this.applyHotkeys = applyHotkeys;
        InitializeComponent();
        Privacy.IsChecked = settings.ScreenBlackout;
        Presets.ItemsSource = new[] { "DesktopHookService", "Bez názvu – Poznámkový blok", "Document1 - Notepad++", "Visual Studio 2026" };
        Presets.SelectedItem = settings.TitlePreset;
        if (Presets.SelectedIndex < 0) Presets.SelectedIndex = 0;
        CustomTitle.Text = settings.CustomTitle ?? "";
        BossTarget.SelectedIndex = Math.Clamp(settings.BossTarget, 0, 2);
        chkAutoCaptureClipboard.IsChecked = settings.CaptureClipboard;
        AutoFallback.IsChecked = settings.AutoFallback;
        GeminiFallback.IsChecked = settings.PreferGeminiFallback;
        GeminiFallback.IsEnabled = settings.AutoFallback;
        Knowledge.IsChecked = settings.InjectKnowledge;
        TemporaryChats.IsChecked = settings.TemporaryChats;
        History.IsChecked = settings.ClearHistory;
        Payloads.IsChecked = settings.DeletePayloads;
        CloseClient.IsChecked = settings.CloseOnPanic;
        Tray.IsChecked = settings.MinimizeToTray;
        ClickThrough.IsChecked = settings.ClickThrough;
        Transparency.Value = settings.Transparency;
        AddHotkey(HotkeyPanel, "Boss Key", 0);
        AddHotkey(HotkeyPanel, "Screen Snip OCR", 1);
        AddHotkey(HotkeyPanel, "Panic Flush", 2);
        AddHotkey(ClipboardHotkeyPanel, "Auto-Capture Clipboard Hotkey", 3);
        RefreshKeys();
        Closing += (_, _) => { if (capture >= 0) FinishCapture(null); };
        PreviewKeyDown += CaptureKey;
        ready = true;
    }

    private void AddHotkey(Panel parent, string label, int index)
    {
        parent.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 8, 0, 4), FontWeight = FontWeights.SemiBold });
        var row = new DockPanel();
        var clear = new Button { Content = "Clear", Padding = new Thickness(8, 3, 8, 3) };
        clear.Click += (_, _) => { capture = index; FinishCapture(""); };
        var rebind = new Button { Content = "Rebind", Margin = new Thickness(0, 0, 6, 0), Padding = clear.Padding };
        rebind.Click += (_, _) => { capture = index; pauseHotkeys(); RefreshKeys(); Feedback.Text = "Press a shortcut with Ctrl, Alt or Shift."; };
        System.Windows.Automation.AutomationProperties.SetName(clear, "Clear " + label);
        System.Windows.Automation.AutomationProperties.SetName(rebind, "Rebind " + label);
        DockPanel.SetDock(clear, Dock.Right);
        DockPanel.SetDock(rebind, Dock.Right);
        row.Children.Add(clear);
        row.Children.Add(rebind);
        var text = new TextBlock { VerticalAlignment = VerticalAlignment.Center };
        currentKeys.Add(text);
        row.Children.Add(text);
        parent.Children.Add(row);
    }

    private void RefreshKeys()
    {
        for (int i = 0; i < currentKeys.Count; i++)
            currentKeys[i].Text = i == capture ? "Waiting for keys…" : string.IsNullOrWhiteSpace(settings.Hotkeys[i]) ? "Disabled" : settings.Hotkeys[i];
    }

    private void CaptureKey(object sender, KeyEventArgs e)
    {
        if (capture < 0) return;
        e.Handled = true;
        Key key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key == Key.Escape) { FinishCapture(null); return; }
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift) return;
        var modifiers = Keyboard.Modifiers;
        if (modifiers == ModifierKeys.None || modifiers.HasFlag(ModifierKeys.Windows)) return;
        var parts = new List<string>();
        if (modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        parts.Add(key == Key.Delete ? "Del" : key.ToString());
        FinishCapture(string.Join("+", parts));
    }

    private void FinishCapture(string? key)
    {
        var proposed = (string[])settings.Hotkeys.Clone();
        if (key != null) proposed[capture] = key;
        capture = -1;
        bool changed = applyHotkeys(proposed);
        Feedback.Text = changed ? "" : "That combination is unavailable. The previous shortcuts were restored.";
        RefreshKeys();
        if (changed && key != null) Save();
    }

    private void OptionsChanged(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        settings.ScreenBlackout = Privacy.IsChecked == true;
        settings.TitlePreset = Presets.SelectedItem as string ?? "DesktopHookService";
        settings.CustomTitle = CustomTitle.Text;
        settings.BossTarget = Math.Max(0, BossTarget.SelectedIndex);
        settings.CaptureClipboard = chkAutoCaptureClipboard.IsChecked == true;
        settings.AutoFallback = AutoFallback.IsChecked == true;
        settings.PreferGeminiFallback = GeminiFallback.IsChecked == true;
        GeminiFallback.IsEnabled = settings.AutoFallback;
        settings.InjectKnowledge = Knowledge.IsChecked == true;
        settings.TemporaryChats = TemporaryChats.IsChecked == true;
        settings.ClearHistory = History.IsChecked == true;
        settings.DeletePayloads = Payloads.IsChecked == true;
        settings.CloseOnPanic = CloseClient.IsChecked == true;
        settings.MinimizeToTray = Tray.IsChecked == true;
        settings.ClickThrough = ClickThrough.IsChecked == true;
        settings.Transparency = (int)Transparency.Value;
        apply();
        Save();
    }

    private void Save()
    {
        try { settings.Save(); }
        catch (Exception error) when (error is System.IO.IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        { Feedback.Text = "Applied for this session. Could not save appsettings.json."; }
    }

    private void DoneClick(object sender, RoutedEventArgs e) => Close();
}
