using System.Windows;
using System.Windows.Controls;

namespace DesktopHookService.Controls;

// A small button that copies text and shows "✔ Copied" for a moment.
public static class ClipboardButton
{
    public static Button Create(string caption, Func<string> text)
    {
        var button = new Button { Content = caption, Style = (Style)Application.Current.FindResource("SmallButton") };
        int copyVersion = 0;
        button.Click += async (_, _) =>
        {
            int version = ++copyVersion;
            button.Content = Copy(text()) ? "✔ Copied" : "Copy failed";
            button.ToolTip = button.Content;
            await Task.Delay(1500);
            if (version != copyVersion) return;
            button.Content = caption;
            button.ToolTip = caption;
        };
        return button;
    }

    public static bool Copy(string text)
    {
        try
        {
            Clipboard.SetDataObject(text, true);
            return true;
        }
        catch (System.Runtime.InteropServices.ExternalException)
        {
            return false; // another program is holding the clipboard
        }
    }
}
