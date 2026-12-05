using System.Windows;
using System.Windows.Controls;

namespace DesktopHookService;

public partial class MainWindow
{
    private static Dictionary<string, MessageNode> SyncMessageTree(ChatSession chat, bool initialize = false)
    {
        if (chat.MessageNodes.Count == 0)
        {
            if (!initialize) return new();
            chat.MessageNodes.Add(new MessageNode { Id = chat.Id });
        }
        var index = chat.MessageNodes.ToDictionary(node => node.Id, StringComparer.Ordinal);
        MessageNode parent = chat.MessageNodes[0];
        foreach (ChatMessage message in chat.Messages)
        {
            if (!index.TryGetValue(message.Id, out var item))
            {
                item = new MessageNode { Id = message.Id, ParentId = parent.Id, Message = message };
                parent.ChildrenIds.Add(item.Id);
                chat.MessageNodes.Add(item);
                index.Add(item.Id, item);
            }
            item.Message = message;
            parent.ActiveChildIndex = parent.ChildrenIds.IndexOf(item.Id);
            parent = item;
        }
        return index;
    }

    private async void EditChatMessage(ChatMessage original)
    {
        if (_busy || panicRunning || HasProjectDraft() || (settings.TemporaryChats && !_current.IsTemporary))
        {
            HintText.Text = "Finish the current request or clear the current draft before editing a sent message.";
            return;
        }

        int position = _current.Messages.IndexOf(original);
        if (position < 0) return;
        var editor = ToolTextBox();
        editor.Text = original.Content;
        editor.AcceptsReturn = true;
        editor.TextWrapping = TextWrapping.Wrap;
        editor.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        var send = new Button { Content = "Send as new branch", Margin = new Thickness(0, 12, 0, 0) };
        var layout = new DockPanel { Margin = new Thickness(16), Children = { send, editor } };
        DockPanel.SetDock(send, Dock.Bottom);
        var dialog = ToolsDialog("Edit message", 600, 370, layout);
        send.Click += (_, _) => { if (!string.IsNullOrWhiteSpace(editor.Text)) dialog.DialogResult = true; };
        dialog.Loaded += (_, _) => { editor.Focus(); editor.SelectAll(); };
        if (dialog.ShowDialog() != true || editor.Text == original.Content) return;

        var chat = _current;
        SyncMessageTree(chat, initialize: true);
        var previous = chat.Messages.ToList();
        chat.Messages = previous.Take(position).ToList();
        await SendAsync(edited: new ChatMessage { Content = editor.Text, Images = original.Images.ToList(), Files = original.Files.ToList() });
        if (chat.Messages.Count == position)
        {
            chat.Messages = previous;
            ShowChat(chat);
        }
    }

    private void AddBranchNavigation(ChatSession chat, ChatMessage message)
    {
        if (message.Role != "user" || chat.MessageNodes.Count == 0) return;
        var item = chat.MessageNodes.Find(node => node.Id == message.Id);
        var parent = item == null ? null : chat.MessageNodes.Find(node => node.Id == item.ParentId);
        if (parent == null || parent.ChildrenIds.Count < 2) return;
        int position = parent.ChildrenIds.IndexOf(message.Id);
        if (position < 0) return;
        var previous = new Button { Content = "<", IsEnabled = position > 0, ToolTip = "Previous branch" };
        var next = new Button { Content = ">", IsEnabled = position + 1 < parent.ChildrenIds.Count, ToolTip = "Next branch" };
        previous.Click += (_, _) => SelectBranch(chat, parent.Id, position - 1);
        next.Click += (_, _) => SelectBranch(chat, parent.Id, position + 1);
        var bar = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Right, Orientation = Orientation.Horizontal,
            Margin = new Thickness(0, 3, 5, 3),
            Children = { previous, new TextBlock { Text = $" {position + 1}/{parent.ChildrenIds.Count} ", Foreground = Res("Text") }, next }
        };
        MessagesPanel.Children.Add(bar);
    }

    private void SelectBranch(ChatSession chat, string parentId, int choice)
    {
        if (_busy || chat != _current) return;
        var nodes = SyncMessageTree(chat);
        if (!nodes.TryGetValue(parentId, out var parent) || choice < 0 || choice >= parent.ChildrenIds.Count) return;
        parent.ActiveChildIndex = choice;
        var active = new List<ChatMessage>();
        var seen = new HashSet<string>();
        var node = chat.MessageNodes[0];
        while (node.ActiveChildIndex >= 0 && node.ActiveChildIndex < node.ChildrenIds.Count &&
            nodes.TryGetValue(node.ChildrenIds[node.ActiveChildIndex], out var child) && seen.Add(child.Id))
        {
            node = child;
            if (node.Message != null) active.Add(node.Message);
        }
        chat.Messages = active;
        SaveCurrent();
        ShowChat(chat);
    }
}
