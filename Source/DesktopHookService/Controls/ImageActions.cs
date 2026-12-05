using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using DesktopHookService.Services;

namespace DesktopHookService.Controls;

internal static class ImageActions
{
    internal static FrameworkElement Thumbnail(string name, UIElement preview, bool inDraft)
    {
        var open = new Button { Content = preview, Style = (Style)Application.Current.FindResource("SmallButton"),
            Padding = new Thickness(0), ToolTip = "Open image viewer" };
        System.Windows.Automation.AutomationProperties.SetName(open, "Open image viewer");
        open.Click += (_, _) => (Window.GetWindow(open) as MainWindow)?.OpenChatImage(name, inDraft);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 3, 0, 0) };
        AddAction(actions, "Copy image", () => Copy(name), feedback: true);
        AddAction(actions, "Save as…", () => Save(Window.GetWindow(open), name));
        if (!inDraft)
            AddAction(actions, "Add to prompt", () => (Window.GetWindow(open) as MainWindow)?.AddChatImageToPrompt(name));
        var card = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 2, 0, 6) };
        card.Children.Add(open);
        card.Children.Add(actions);
        return card;
    }

    private static void AddAction(Panel target, string title, Action run, bool feedback = false)
    {
        var button = new Button { Content = title, Style = (Style)Application.Current.FindResource("SmallButton"),
            Margin = new Thickness(0, 0, 6, 0) };
        int revision = 0;
        button.Click += async (_, _) =>
        {
            int click = ++revision;
            try
            {
                run();
                if (feedback) button.Content = "✓ Copied";
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or
                System.Runtime.InteropServices.ExternalException or FileFormatException)
            { button.Content = "Couldn’t complete"; button.ToolTip = ex.Message; }
            await Task.Delay(1500);
            if (click == revision) button.Content = title;
        };
        target.Children.Add(button);
    }

    internal static void Copy(string name)
    {
        if (!Relay.IsViewableImage(name)) throw new IOException("Invalid image reference.");
        Clipboard.SetImage(Relay.DecodeOriginalImage(name));
    }

    internal static void Save(Window? owner, string name)
    {
        var original = Relay.ReadOriginalImage(name);
        string extension = Path.GetExtension(original.FileName);
        var picker = new SaveFileDialog { FileName = original.FileName, DefaultExt = extension,
            Filter = extension.Length > 0 ? $"Original format (*{extension})|*{extension}" : "All files|*.*" };
        if ((owner == null ? picker.ShowDialog() : picker.ShowDialog(owner)) != true) return;
        File.WriteAllBytes(picker.FileName, original.Bytes);
    }
}
