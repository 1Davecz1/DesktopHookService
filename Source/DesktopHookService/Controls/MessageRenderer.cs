using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopHookService.Services;
using DesktopHookService.UI.Controls;

namespace DesktopHookService.Controls;

// Turns a chat message into WPF elements: plain text with light Markdown (headings, bullets,
// **bold**, `inline code`) and fenced ``` code blocks in a dark box with a Copy Code button.
public static class MessageRenderer
{
    private static readonly FontFamily Mono = new("Cascadia Mono, Consolas, Courier New");

    // Pass a Typewriter to reveal the text word by word; without one everything shows at once.
    public static FrameworkElement Build(ChatMessage message, Typewriter? writer = null, Action? edit = null)
    {
        bool isUser = message.Role == "user";
        var stack = new StackPanel();

        string who = isUser ? "You" : EngineNames.Label(message.Model);
        var copy = ClipboardButton.Create("Copy", () => message.Content); // the raw text, Markdown included
        copy.Background = Brushes.Transparent;
        copy.Foreground = Brush("#B8B8B8");
        copy.Padding = new Thickness(6, 0, 6, 1);
        copy.ToolTip = "Copy this message";
        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 4), MinWidth = 150 };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        if (isUser && edit != null)
        {
            var pencil = new Button { Content = "✎", ToolTip = "Edit message and create branch", Padding = new Thickness(5, 0, 5, 0) };
            System.Windows.Automation.AutomationProperties.SetName(pencil, "Edit message");
            DockPanel.SetDock(pencil, Dock.Right);
            pencil.Click += (_, _) => edit();
            header.Children.Add(pencil);
        }
        header.Children.Add(new TextBlock
        {
            Text = $"{who}  ·  {message.Time:HH:mm}",
            Foreground = Brush(message.IsError ? "#F66151" : "#A1A1AA"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        });
        stack.Children.Add(header);

        foreach (string image in message.Images) stack.Children.Add(BuildImage(image));
        foreach (var file in message.Files) stack.Children.Add(BuildFileChip(file));
        foreach (var part in Split(message.Content))
            stack.Children.Add(part.IsCode ? BuildCode(part.Text, part.Language, writer) : BuildText(part.Text, writer, isUser, message.Content));

        // Token badge: kolik ta odpoved realne stala.
        if (!isUser && !message.IsError && (message.Usage != null || message.DurationMs != null))
            stack.Children.Add(new TextBlock
            {
                Text = string.Join(" · ", new[] { message.ModelUsed ?? who, message.DurationMs is long ms ? $"{ms / 1000d:0.0}s" : null, message.Usage is { } used ? $"{used.InputTokens:N0} input tokens{(used.CachedInputTokens is > 0 ? $" ({used.CachedInputTokens:N0} cached)" : "")} · {used.OutputTokens:N0} output tokens" : "Token counts unavailable" }.Where(value => value != null)),
                Foreground = Brush("#A1A1AA"),
                FontSize = 11,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 6, 0, 0),
            });

        var bubble = new Border
        {
            Child = stack,
            Padding = new Thickness(14, 10, 14, 12),
            CornerRadius = new CornerRadius(10),
            Margin = new Thickness(isUser ? 80 : 0, 6, isUser ? 0 : 80, 6),
            HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            Background = Brush(isUser ? "#3F3F46" : message.IsError ? "#3A2424" : "#27272A"),
            BorderBrush = Brush(message.IsError ? "#C7162B" : isUser ? "#6366F1" : "#3F3F46"),
            BorderThickness = new Thickness(isUser ? 0 : 1, 0, isUser ? 2 : 0, 0),
        };
        bubble.ContextMenu = CopyMenu(message.Content);
        return bubble;
    }

    // ---- splitting text and ``` code fences ------------------------------------------------------

    private record Part(bool IsCode, string Text, string Language);

    private static List<Part> Split(string content)
    {
        var parts = new List<Part>();
        var lines = content.Replace("\r\n", "\n").Split('\n');
        var buffer = new List<string>();
        bool inCode = false;
        string language = "";
        string marker = ""; // the ``` or ~~~ that opened the current block

        void Flush(bool code)
        {
            string text = string.Join("\n", buffer);
            if (code || text.Trim().Length > 0) parts.Add(new Part(code, code ? text : text.Trim('\n'), language));
            buffer.Clear();
        }

        foreach (string line in lines)
        {
            var fence = Regex.Match(line, @"^\s*(`{3,}|~{3,})\s*([^`]*)$");
            if (fence.Success && !inCode)
            {
                Flush(false);
                marker = fence.Groups[1].Value;
                language = fence.Groups[2].Value.Trim();
                inCode = true;
                continue;
            }
            // Only the same character, at least as long and with nothing after it, closes the block.
            if (fence.Success && fence.Groups[1].Value[0] == marker[0] && fence.Groups[1].Length >= marker.Length
                && fence.Groups[2].Value.Trim().Length == 0)
            {
                Flush(true);
                inCode = false;
                language = "";
                continue;
            }
            buffer.Add(line);
        }
        Flush(inCode); // an unclosed fence still shows as code
        return parts;
    }

    // ---- plain text with light Markdown ----------------------------------------------------------

    // Selectable text - muzes zkopirovat jen par slov a neseris celej prompt
    // Read-only, no box and no focus frame, so it looks like plain text but the mouse can highlight it.
    public static T Selectable<T>(T box) where T : TextBoxBase
    {
        box.IsReadOnly = true;                 // cist jo, prepisovat ne
        box.IsUndoEnabled = false;             // neni co vracet, setri pamet
        box.Background = Brushes.Transparent;  // zadny bily ramecek, splyne s bublinou
        box.BorderThickness = new Thickness(0);
        box.Padding = new Thickness(0);
        box.FocusVisualStyle = null;
        box.Cursor = Cursors.IBeam;
        box.SelectionBrush = Brush("#007ACC");
        box.Foreground = Brush("#F4F4F5");
        box.FontSize = 14;
        // A text box swallows the mouse wheel; pass it on so the chat keeps scrolling.
        box.PreviewMouseWheel += (_, e) =>
        {
            e.Handled = true;
            (box.Parent as UIElement)?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent });
        };
        return box;
    }

    // Your own messages: a TextBox (it sizes to its text, so the bubble stays narrow).
    // Answers: a RichTextBox, which keeps bold, headings and inline code while being selectable.
    private static UIElement BuildText(string text, Typewriter? writer, bool isUser, string wholeMessage)
    {
        if (isUser)
        {
            var plain = Selectable(new TextBox { Text = text, TextWrapping = TextWrapping.Wrap });
            plain.ContextMenu = SelectionMenu(plain, wholeMessage);
            writer?.Add(plain, text, shown => plain.Text = shown);
            return plain;
        }

        var paragraph = new Paragraph { Margin = new Thickness(0), LineHeight = 21 };
        FillText(paragraph, text);
        var rich = Selectable(new RichTextBox { Margin = new Thickness(-5, 0, -5, 0) }); // cancels the editor's built-in side gap
        rich.Document = new FlowDocument(paragraph)
        {
            PagePadding = new Thickness(0),
            TextAlignment = TextAlignment.Left,
            FontFamily = SystemFonts.MessageFontFamily,
            FontSize = 14,
        };
        rich.ContextMenu = SelectionMenu(rich, wholeMessage);
        writer?.Add(rich, text, shown => FillText(paragraph, shown));
        return rich;
    }

    private static ContextMenu SelectionMenu(TextBoxBase box, string wholeMessage)
    {
        var menu = CopyMenu(wholeMessage);
        menu.Items.Insert(0, new MenuItem { Header = "Copy selection", Command = ApplicationCommands.Copy, CommandTarget = box });
        menu.Items.Insert(1, new MenuItem { Header = "Select all", Command = ApplicationCommands.SelectAll, CommandTarget = box });
        return menu;
    }

    private static void FillText(Paragraph block, string text)
    {
        block.Inlines.Clear();
        var lines = text.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            var heading = Regex.Match(line, @"^(#{1,6})\s+(.*)$");
            if (line.StartsWith("> ⚠️ **Quota Limit Reached:**", StringComparison.Ordinal))
            {
                var warning = new Span { Foreground = Brush("#FFC07B") };
                AddInlines(warning.Inlines, line[2..]);
                block.Inlines.Add(warning);
            }
            else if (heading.Success)
            {
                var span = new Span { FontWeight = FontWeights.Bold, FontSize = heading.Groups[1].Length <= 2 ? 17 : 15 };
                AddInlines(span.Inlines, heading.Groups[2].Value);
                block.Inlines.Add(span);
            }
            else
            {
                var bullet = Regex.Match(line, @"^(\s*)[-*]\s+(.*)$");
                if (bullet.Success) { block.Inlines.Add(new Run(bullet.Groups[1].Value + "  •  ")); line = bullet.Groups[2].Value; }
                AddInlines(block.Inlines, line);
            }
            if (i < lines.Length - 1) block.Inlines.Add(new LineBreak());
        }
    }

    // **bold** and `inline code`
    private static void AddInlines(InlineCollection inlines, string line)
    {
        foreach (string piece in Regex.Split(line, @"(\*\*[^*]+\*\*|`[^`]+`)"))
        {
            if (piece.Length == 0) continue;
            if (piece.StartsWith("**") && piece.EndsWith("**") && piece.Length > 4)
                inlines.Add(new Run(piece[2..^2]) { FontWeight = FontWeights.Bold });
            else if (piece.StartsWith('`') && piece.EndsWith('`') && piece.Length > 2)
                inlines.Add(new Run(piece[1..^1]) { FontFamily = Mono, Background = Brush("#18181B"), Foreground = Brush("#F8A26B") });
            else
                inlines.Add(new Run(piece));
        }
    }

    // ---- code blocks -----------------------------------------------------------------------------

    private static UIElement BuildCode(string code, string language, Typewriter? writer)
    {
        var copy = ClipboardButton.Create("Copy Code", () => code);

        var inject = new Button
        {
            Content = @"Inject to X:\",
            Style = (Style)Application.Current.FindResource("SmallButton"),
            Margin = new Thickness(0, 0, 6, 0),
        };
        inject.Click += async (_, _) =>
        {
            var dialog = new InjectWindow(language, code) { Owner = Window.GetWindow(inject) };
            if (dialog.ShowDialog() != true) return;
            inject.Content = "✔ Injected";
            inject.Foreground = Brush("#33D17A");
            inject.ToolTip = dialog.SavedPath;
            await Task.Delay(4000);
            inject.Content = @"Inject to X:\";
            inject.Foreground = Brush("#F4F4F5");
        };

        var header = new DockPanel { Margin = new Thickness(10, 5, 6, 5) };
        DockPanel.SetDock(copy, Dock.Right);
        header.Children.Add(copy);
        DockPanel.SetDock(inject, Dock.Right);
        header.Children.Add(inject);
        header.Children.Add(new TextBlock
        {
            Text = CodeLanguage.Label(language),
            Foreground = Brush("#A1A1AA"),
            FontSize = 11,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var codeLine = new Paragraph { Margin = new Thickness(0), LineHeight = 19 };
        var body = Selectable(new RichTextBox
        {
            IsReadOnly = true,
            FontFamily = Mono,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
        });
        body.Padding = new Thickness(10, 2, 10, 10);
        body.Document = new FlowDocument(codeLine) { PagePadding = new Thickness(0), FontFamily = Mono };
        body.ContextMenu = SelectionMenu(body, code);
        DataObject.AddCopyingHandler(body, (_, args) =>
        {
            args.CancelCommand();
            string selected = body.Selection.Text;
            if (selected.Length == 0) return;
            try { Clipboard.SetText(selected); }
            catch (System.Runtime.InteropServices.ExternalException) { }
        });
        void PaintCode(string value)
        {
            codeLine.Inlines.Clear();
            // Barvy jen na obrazovce, do schránky jde samotný kód.
            var tokens = ClientSyntaxHighlighter.Tokenize(value, language);
            int pos = 0;
            void Emit(int from, int to, System.Windows.Media.Brush brush)
            {
                if (to > from) codeLine.Inlines.Add(new Run(value.Substring(from, to - from)) { Foreground = brush });
            }
            foreach (var token in tokens)
            {
                Emit(pos, token.Start, VsDarkPalette.Plain);
                Emit(token.Start, token.End, VsDarkPalette.For(token.Type));
                pos = token.End;
            }
            Emit(pos, value.Length, VsDarkPalette.Plain);
        }
        PaintCode(code);

        var panel = new DockPanel();
        var bar = new Border { Child = header, Background = Brush("#111113"), CornerRadius = new CornerRadius(6, 6, 0, 0) };
        DockPanel.SetDock(bar, Dock.Top);
        panel.Children.Add(bar);
        int lines = code.Count(character => character == '\n') + 1;
        // Finished long blocks get the virtualised Visual Studio previewer (line numbers, scrolling);
        // while text is still being typed out the light RichTextBox is repainted instead.
        VSCodePreviewer? preview = null;
        if (lines > 15 && writer == null)
        {
            preview = new VSCodePreviewer { Height = 280, Margin = new Thickness(6, 0, 6, 6) };
            preview.SetCode(code, language);
        }
        if (lines > 15)
        {
            body.MaxHeight = 132;
            body.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
            var fold = new Button
            {
                Content = $"Expand Code ({lines} lines)",
                Style = (Style)Application.Current.FindResource("SmallButton"),
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(10, 3, 0, 5)
            };
            bool expanded = false;
            fold.Click += (_, _) =>
            {
                expanded = !expanded;
                fold.Content = expanded ? "Collapse Code" : $"Expand Code ({lines} lines)";
                body.MaxHeight = expanded ? double.PositiveInfinity : 132;
                if (preview != null) preview.Height = expanded ? 560 : 280;
                body.VerticalScrollBarVisibility = expanded ? ScrollBarVisibility.Disabled : ScrollBarVisibility.Hidden;
                if (expanded) body.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(.45, 1, TimeSpan.FromMilliseconds(170)));
            };
            DockPanel.SetDock(fold, Dock.Bottom);
            panel.Children.Add(fold);
        }
        panel.Children.Add(preview != null ? preview : body);
        var box = new Border
        {
            Child = panel,
            Background = Brush("#1E1E1E"),
            CornerRadius = new CornerRadius(6),
            BorderBrush = Brush("#3F3F46"),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(0, 6, 0, 6),
        };
        // Copy Code and Inject always use the complete code, even while it is still being typed out.
        writer?.Add(box, code, PaintCode);
        return box;
    }

    private static UIElement BuildFileChip(FileAttachment file) => new Border
    {
        Background = Brush("#2A2A2A"),
        CornerRadius = new CornerRadius(6),
        Padding = new Thickness(8, 4, 8, 4),
        Margin = new Thickness(0, 0, 0, 6),
        HorizontalAlignment = HorizontalAlignment.Left,
        Child = new TextBlock { Text = $"📄 {file.Name}", Foreground = Brush("#F4F4F5"), FontSize = 12 },
    };

    // ---- images ----------------------------------------------------------------------------------

    private static UIElement BuildImage(string fileName)
    {
        if (!Relay.IsViewableImage(fileName))
            return new TextBlock { Text = "[Invalid image reference]", Foreground = Brush("#A1A1AA") };
        try
        {
            BitmapImage bitmap = Relay.LoadImage(fileName, decodeWidth: 480);
            return ImageActions.Thumbnail(fileName, new Image { Source = bitmap, MaxHeight = 260, HorizontalAlignment = HorizontalAlignment.Left }, inDraft: false);
        }
        catch (FileNotFoundException)
        {
            return new TextBlock { Text = $"[image {fileName} is no longer available]", Foreground = Brush("#A1A1AA"), FontStyle = FontStyles.Italic };
        }
        catch (Exception)
        {
            return new TextBlock { Text = $"[image {fileName} can't be opened]", Foreground = Brush("#A1A1AA"), FontStyle = FontStyles.Italic };
        }
    }

    private static ContextMenu CopyMenu(string text)
    {
        var item = new MenuItem { Header = "Copy message" };
        item.Click += (_, _) => ClipboardButton.Copy(text);
        return new ContextMenu { Items = { item } };
    }

    public static SolidColorBrush Brush(string hex) => new((Color)ColorConverter.ConvertFromString(hex));
}
