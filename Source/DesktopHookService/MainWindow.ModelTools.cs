using System.IO;
using System.Windows;
using System.Windows.Controls;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class MainWindow
{
    private List<string> Favorites => settings.FavoriteModels ??= [];
    private List<string> Recents => settings.RecentModels ??= [];
    private string ProjectUsageName => CurrentProject?.Name ?? "General";

    private int ModelOrder(string tag)
    {
        if (Favorites.Contains(tag)) return -1;
        int index = Recents.IndexOf(tag);
        return index >= 0 ? index : int.MaxValue;
    }

    private void RememberModel(string tag)
    {
        if (Recents.FirstOrDefault() == tag) return;
        Recents.Remove(tag);
        Recents.Insert(0, tag);
        if (Recents.Count > 10) Recents.RemoveAt(10);
        SaveModelPreferences();
    }

    private void SaveModelPreferences()
    {
        try { settings.Save(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { HintText.Text = "Model preferences couldn’t be saved: " + e.Message; }
    }

    private sealed record ModelChoice(string Provider, string Tag, string Name)
    {
        public override string ToString() => $"{EngineNames.Label(Provider)} · {Name}";
    }

    private ModelChoice[] AvailableModels()
    {
        var list = new List<ModelChoice>();
        foreach (var (provider, models, enabled) in new[]
        {
            ("claude", ClaudeModels, true), ("codex", CodexModels, true),
            ("gemini", GeminiModels, GeminiProvider.IsEnabled), ("groq", GroqModels, GroqProvider.IsEnabled),
        })
            if (enabled) list.AddRange(models.Select(model => new ModelChoice(provider, model.Tag, model.Name)));
        return list.OrderBy(item => ModelOrder(item.Tag)).ToArray();
    }

    private Window ToolsDialog(string title, double width, double height, UIElement content) =>
        new() { Owner = this, Title = title, Width = width, Height = height, MinHeight = 320, MinWidth = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Res("WindowBg"),
            Foreground = Res("Text"), FontFamily = FontFamily, Content = content };

    private TextBox ToolTextBox() => new()
    {
        Background = Res("InputBg"), Foreground = Res("Text"), CaretBrush = Res("Text"),
        BorderBrush = Res("Line"), Padding = new Thickness(8),
    };

    private void SelectModelChoice(ModelChoice model)
    {
        CmbProvider.SelectedItem = CmbProvider.Items.OfType<ComboBoxItem>().First(item => Equals(item.Tag, model.Provider));
        FillModels(model.Tag);
        _current.ModelId = model.Tag;
    }

    private void Models_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        var search = ToolTextBox();
        System.Windows.Automation.AutomationProperties.SetName(search, "Search models");
        var list = new ListBox { Background = Res("InputBg"), Foreground = Res("Text"), BorderThickness = new Thickness(0) };
        var star = new Button { Content = "Toggle favorite", Margin = new Thickness(0, 0, 8, 0) };
        var use = new Button { Content = "Use model", IsDefault = true };
        var rows = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 10, 0, 0), Children = { star, use }};
        var layout = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(search, Dock.Top); DockPanel.SetDock(rows, Dock.Bottom);
        layout.Children.Add(search); layout.Children.Add(rows); layout.Children.Add(list);
        var dialog = ToolsDialog("Choose a model", 540, 520, layout);
        void Refresh(string? keep)
        {
            list.Items.Clear();
            foreach (var model in AvailableModels().Where(m => m.ToString().Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase) ||
                m.Tag.Contains(search.Text.Trim(), StringComparison.OrdinalIgnoreCase)))
            {
                string prefix = Favorites.Contains(model.Tag) ? "★ " : Recents.Contains(model.Tag) ? "Recent · " : "";
                var item = new ListBoxItem { Content = prefix + model, Tag = model };
                list.Items.Add(item);
                if (model.Tag == keep) list.SelectedItem = item;
            }
            if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
        }
        void Pick()
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not ModelChoice model) return;
            SelectModelChoice(model);
            dialog.DialogResult = true;
        }
        use.Click += (_, _) => Pick();
        list.MouseDoubleClick += (_, _) => Pick();
        star.Click += (_, _) =>
        {
            if ((list.SelectedItem as ListBoxItem)?.Tag is not ModelChoice model) return;
            if (!Favorites.Remove(model.Tag)) Favorites.Add(model.Tag);
            SaveModelPreferences();
            FillModels(SelectedModelTag);
            Refresh(model.Tag);
        };
        search.TextChanged += (_, _) => Refresh(null);
        Refresh(SelectedModelTag);
        dialog.Loaded += (_, _) => search.Focus();
        dialog.ShowDialog();
    }

    private void DailyUsage_Click(object sender, RoutedEventArgs e)
    {
        var totals = LifetimeAnalytics.Read(_chats);
        var days = new ComboBox { ItemsSource = totals?.Days.Keys.OrderByDescending(date => date).ToArray() ?? [],
            SelectedIndex = 0, Margin = new Thickness(0, 0, 0, 10) };
        var output = ToolTextBox();
        output.IsReadOnly = true; output.TextWrapping = TextWrapping.Wrap; output.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var layout = new DockPanel { Margin = new Thickness(16) };
        DockPanel.SetDock(days, Dock.Top); layout.Children.Add(days); layout.Children.Add(output);
        void Refresh()
        {
            if (days.SelectedItem is not string date || totals == null || !totals.Days.TryGetValue(date, out var day))
            { output.Text = "No daily data yet. Usage from regular replies will appear here as models report tokens."; return; }
            string Section(string title, Dictionary<string, long> group) => title + "\n" +
                string.Join("\n", group.OrderByDescending(entry => entry.Value).Select(entry => $"{entry.Key} · {entry.Value:N0} tokens"));
            output.Text = string.Join("\n\n", Section("Projects", day.Projects), Section("Providers", day.Providers),
                Section("Attachments on the new message", day.Attachments)) +
                "\n\nReported tokens only. Temporary chats and older unclassified totals are excluded.";
        }
        days.SelectionChanged += (_, _) => Refresh();
        Refresh();
        ToolsDialog("Daily token breakdown", 560, 510, layout).ShowDialog();
    }
}
