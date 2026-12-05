using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DesktopHookService.Services;

namespace DesktopHookService;

// Sidebar search and the context bar.
public partial class MainWindow
{
    // ==================== Sidebar search ====================

    private ICollectionView ChatView => CollectionViewSource.GetDefaultView(_chats);

    private void SetUpSearch() =>
        ChatView.Filter = item => item is ChatSession chat && (chat.ProjectId ?? "") == (CurrentProject?.Id ?? "") &&
            ChatSearch.Matches(chat, ChatFilterBox.Text);

    private void ChatFilter_Changed(object sender, TextChangedEventArgs e)
    {
        ChatFilterHint.Visibility = ChatFilterBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var chat in _chats) chat.SearchSnippet = ChatSearch.Snippet(chat, ChatFilterBox.Text);
        ChatView.Refresh();
        ChatList.SelectedItem = ChatList.Items.Contains(_current) ? _current : null;
        NoMatchText.Visibility = ChatList.Items.Count == 0 && ChatFilterBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // ==================== Context / token bar ====================

    private void UpdateContextBar()
    {
        int tokens = TokenEstimator.Estimate(_current);
        double percent = 100.0 * tokens / TokenEstimator.ContextLimit;
        ContextText.Text = $"Context: ~{TokenEstimator.Short(tokens)} / {TokenEstimator.Short(TokenEstimator.ContextLimit)} tokens";
        ContextPercent.Text = tokens > 0 && percent < 1 ? "<1%" : $"{Math.Min(percent, 100):0}%";
        ContextBar.Value = Math.Min(percent, 100);
        ContextBar.Foreground = Res(percent < 60 ? "Green" : percent < 85 ? "Amber" : "Red");
    }
}
