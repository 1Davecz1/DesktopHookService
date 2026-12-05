using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows.Interop;
using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media.Animation;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using DesktopHookService.Controls;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class MainWindow : Window
{
    private const string DefaultHint = "Enter to send  ·  Shift+Enter for a new line  ·  Drop or paste files and images  ·  Alt+S reads screen text";
    private static readonly TimeSpan AnswerTimeout = TimeSpan.FromMinutes(11);

    private readonly ObservableCollection<ChatSession> _chats;
    private readonly StatusReader _status = new();
    private readonly DispatcherTimer _statusTimer = new() { Interval = TimeSpan.FromSeconds(2) };
    private ChatSession _current = new();
    private bool _busy;
    private readonly HistoryCache _history = new(AppPaths.HistoryFile);
    private MiniWindow? _mini;
    private bool _snipping;
    private bool _exiting;
    private string? _activeTemporaryRequest;
    private Typewriter? _typewriter;
    private WatcherState _watcherState = WatcherState.DriveOnly;
    private bool _checkingStatus;

    private const uint WDA_NONE = 0;
    private const uint WDA_MONITOR = 1;
    private const uint WDA_EXCLUDEFROMCAPTURE = 0x11;
    private bool privacyActive;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowDisplayAffinity(IntPtr hWnd, uint dwAffinity);

    public void SetDisplayPrivacy(bool enable)
    {
        privacyActive = enable;
        foreach (Window window in Application.Current.Windows)
            ApplyDisplayPrivacy(window);
    }

    private void ApplyDisplayPrivacy(Window window)
    {
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;

        bool applied = privacyActive
            ? SetWindowDisplayAffinity(handle, WDA_EXCLUDEFROMCAPTURE) || SetWindowDisplayAffinity(handle, WDA_MONITOR)
            : SetWindowDisplayAffinity(handle, WDA_NONE);
        if (!applied) HintText.Text = $"Windows could not change display protection (error {Marshal.GetLastWin32Error()}).";
    }

    static MainWindow()
    {
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent,
            new RoutedEventHandler((sender, _) =>
            {
                if (sender is Window window && Application.Current?.MainWindow is MainWindow main && main.privacyActive)
                    main.ApplyDisplayPrivacy(window);
            }));
    }

    public MainWindow()
    {
        InitializeComponent();
        dropOverlayTimer.Tick += (_, _) =>
        {
            dropOverlayTimer.Stop();
            DropOverlay.Visibility = Visibility.Collapsed;
        };
        Loaded += (_, _) => ApplySettings();
        _chats = new ObservableCollection<ChatSession>(ChatStore.LoadAll(out int encryptedChatsUnavailable));
        ChatList.ItemsSource = _chats;
        InitializeProjects();
        SetUpSearch();
        SetUpPaste();
        HintText.Text = encryptedChatsUnavailable > 0
            ? $"{encryptedChatsUnavailable} encrypted chat file(s) could not be opened. Check the local key or file integrity."
            : AppPaths.Notice ?? DefaultHint;

        _statusTimer.Tick += (_, _) => { RefreshStatus(); _ = ReadPendingTitlesAsync(); };
        _statusTimer.Start();
        RefreshStatus();
        ChatSession? activeChat = settings.TemporaryChats ? null :
            _chats.FirstOrDefault(chat => chat.Id == settings.ActiveChatId) ?? _chats.MaxBy(chat => chat.UpdatedAt);
        if (activeChat?.ProjectId is string projectId && _projects.FirstOrDefault(project => project.Id == projectId) is { } project)
        {
            ProjectPicker.SelectedItem = project;
            ChatView.Refresh();
        }
        ShowChat(activeChat ?? CreateProjectChat());
        ChatList.SelectedItem = activeChat;
        InputBox.Focus();

        SourceInitialized += (_, _) =>
        {
            InitializeDesktop();
        };
        Closed += (_, _) =>
        {
            _exiting = true;
            if (_activeTemporaryRequest is string requestId)
            {
                relayCancellation?.Cancel();
                Relay.WithdrawTemporaryRequest(requestId);
            }
            _statusTimer.Stop();
            _typewriter?.Complete(); // stops its timer
            DisposeDesktop();
            Application.Current.Shutdown(); // also closes the hidden mini-widget
        };
    }

    // Used by "--snapshot" (see App.xaml.cs): open a saved chat, pick the model, show the usage panel.
    public Window PrepareSnapshot(string? chatId, bool codex, bool usage, bool help, bool mini)
    {
        var chat = _chats.FirstOrDefault(c => c.Id == chatId);
        if (chat != null) ChatList.SelectedItem = chat;
        if (codex) CmbProvider.SelectedIndex = 1;
        if (usage) Usage_Click(this, new RoutedEventArgs());
        if (help) ShowHelp();
        if (!mini) return this;
        ShowMini();
        return _mini!;
    }

    private string SelectedModel => (CmbProvider.SelectedItem as ComboBoxItem)?.Tag as string ?? "claude";
    private static string ModelName(string model) => EngineNames.Label(model);

    // ---- provider / model / effort pickers (input toolbar) ----
    // Kazdy provider ma svuj seznam modelu; prvni cast je tag (jde na server), druha je jmeno v comboboxu.
    private static readonly (string Tag, string Name)[] ClaudeModels =
    {
        ("opus-5.5", "Opus 5.5"), ("sonnet-5.5", "Sonnet 5.5"), ("fable-5.2", "Fable 5.2 (usage credits)"), ("haiku-5.5", "Haiku 5.5"),
    };
    private static readonly (string Tag, string Name)[] CodexModels =
    {
        ("gpt-6.2-sol", "GPT-6.2 Sol"), ("gpt-6.2-astra", "GPT-6.2 Astra"), ("gpt-6.1-terra", "GPT-6.1 Terra"), ("gpt-6.1-sol", "GPT-6.1 Sol"),
        ("gpt-6-astra", "GPT-6 Astra"), ("gpt-6-sol", "GPT-6 Sol"), ("gpt-6-luna", "GPT-6 Luna"), ("gpt-5.6-sol", "GPT-5.6 Sol"),
        ("gpt-5.6-terra", "GPT-5.6 Terra"), ("gpt-5.6-luna", "GPT-5.6 Luna"),
    };

    private static readonly (string Tag, string Name)[] GeminiModels = [("gemini-3.1-flash-lite", "Gemini 3.1 Flash-Lite")];
    private static readonly (string Tag, string Name)[] GroqModels = [("openai/gpt-oss-20b", "GPT-OSS 20B")];

    private string SelectedModelTag => (CmbModel.SelectedItem as ComboBoxItem)?.Tag as string ?? "sonnet-5.5";
    private int SelectedMaxTokens => (CmbMaxTokens.SelectedItem as ComboBoxItem)?.Tag as string == "2000" ? 2000 : 300;
    // Session persistence: jedno id na cely chat, "+ New Chat" udela novy chat = nove id = cista pamet.
    private string SelectedEffort => (CmbEffort.SelectedItem as ComboBoxItem)?.Tag as string ?? "medium";
    private bool _fillingModels; // behem plneni seznamu ignorujeme eventy, jinak by se prepsal ulozeny vyber

    // Naplni modely podle providera; kdyz ulozeny tag do seznamu nepatri, vezme default.
    private void FillModels(string? tag)
    {
        var models = SelectedModel switch { "groq" => GroqModels, "gemini" => GeminiModels, "codex" => CodexModels, _ => ClaudeModels };
        if (!models.Any(m => m.Tag == tag))
            tag = SelectedModel switch { "groq" => GroqModels[0].Tag, "gemini" => GeminiModels[0].Tag, "codex" => "gpt-6.2-sol", _ => "sonnet-5.5" };
        CmbEffort.IsEnabled = !_busy && SelectedModel is "claude" or "codex";
        _fillingModels = true;
        CmbModel.Items.Clear();
        foreach (var (t, name) in models) CmbModel.Items.Add(new ComboBoxItem { Tag = t, Content = name });
        CmbModel.SelectedItem = CmbModel.Items.OfType<ComboBoxItem>().First(i => (string)i.Tag == tag);
        _fillingModels = false;
    }

    private void CmbProvider_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _current.Model = SelectedModel; // a chat can switch engines and keep its history
        FillModels(_current.ModelId);
        _current.ModelId = SelectedModelTag;
    }

    private void CmbModel_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded && !_fillingModels && CmbModel.SelectedItem != null) _current.ModelId = SelectedModelTag;
    }

    private void CmbMaxTokens_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) _current.MaxTokens = SelectedMaxTokens;
    }

    // Zivy odhad tokenu, at vidis cenu jeste nez to posles.
    private void InputBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        lblTokenCount.Text = $"~{TextMinifier.EstimateTokens(InputBox.Text)} tokens";
        UpdatePipDraft();
    }

    private void CmbEffort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (IsLoaded) _current.Effort = SelectedEffort;
    }

    // ==================== Chats ====================

    // typed = a freshly received answer that should be revealed word by word.
    private void ShowChat(ChatSession chat, ChatMessage? typed = null, bool follow = true)
    {
        _typewriter?.Complete();
        _typewriter = null;
        if (chat != _current) AlertBanner.Visibility = Visibility.Collapsed;
        _current = chat;
        CmbMaxTokens.SelectedIndex = chat.MaxTokens == 2000 ? 1 : 0;
        string? savedModel = chat.ModelId, savedEffort = chat.Effort; // read first: switching provider updates the chat
        CmbProvider.SelectedIndex = chat.Model switch { "groq" => 3, "gemini" => 2, "codex" => 1, _ => 0 };
        FillModels(savedModel);
        CmbEffort.SelectedIndex = savedEffort switch { "low" => 0, "high" => 2, _ => 1 };
        ChatTitle.Text = chat.DisplayTitle;
        MessagesPanel.Children.Clear();
        foreach (var message in chat.Messages)
        {
            if (message != typed)
            {
                AddBranchNavigation(chat, message);
                MessagesPanel.Children.Add(MessageRenderer.Build(message, edit: message.Role == "user" ? () => EditChatMessage(message) : null));
                continue;
            }

            var writer = new Typewriter();
            var bubble = MessageRenderer.Build(message, writer);
            // A click anywhere on the bubble shows the whole answer immediately.
            bubble.PreviewMouseLeftButtonDown += (_, _) => writer.Complete();
            writer.Progressed += FollowTyping;
            MessagesPanel.Children.Add(bubble);
            _typewriter = writer;
        }
        PlacePip(chat.Messages.Count == 0);
        _followTyping = follow;
        if (follow) { _latestPending = false; LatestBadge.Visibility = Visibility.Collapsed; MessagesScroll.ScrollToEnd(); }
        _typewriter?.Start();
        UpdateContextBar();
    }

    private bool _followTyping = true;
    private bool _latestPending;

    // Keeps the newest text in view, unless the user scrolled up to read something else.
    private void FollowTyping()
    {
        if (_followTyping) MessagesScroll.ScrollToEnd();
        else { _latestPending = true; UpdateLatestBadge(); }
    }

    private void Messages_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        // Only react to the user's own scrolling, not to the content growing.
        if (e.ExtentHeightChange == 0 && e.ViewportHeightChange == 0 && e.VerticalChange != 0)
        {
            _followTyping = MessagesScroll.VerticalOffset >= MessagesScroll.ScrollableHeight - 24;
            if (_followTyping) _latestPending = false;
        }
        UpdateLatestBadge();
    }

    private void UpdateLatestBadge()
    {
        LatestBadge.Content = _latestPending ? "New reply ↓" : "Latest ↓";
        LatestBadge.Visibility = !_followTyping && MessagesScroll.ScrollableHeight > 24
            ? Visibility.Visible : Visibility.Collapsed;
    }

    private void NewChat_Click(object sender, RoutedEventArgs e)
    {
        if (_busy) return;
        ChatList.SelectedItem = null;
        ShowChat(CreateProjectChat());
        InputBox.Focus();
    }

    private void ChatList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ChatList.SelectedItem is not ChatSession chat || chat == _current) return;
        if (_busy)
        {
            ChatList.SelectedItem = ChatList.Items.Contains(_current) ? _current : null;
            return;
        }
        ShowChat(chat);
        RememberActiveChat(chat);
    }

    // The chat a context-menu entry belongs to (the row that was right-clicked, not just the selected one).
    private static ChatSession? ChatOf(object menuItem) => (menuItem as FrameworkElement)?.DataContext as ChatSession;

    private void PinChat_Click(object sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is { } chat) SetPinned(chat, !chat.IsPinned);
    }

    private void SetPinned(ChatSession chat, bool pinned)
    {
        chat.IsPinned = pinned;
        TrySaveChat(chat);
        RefreshSidebar();
    }

    private void RenameChat_Click(object sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is not { } chat) return;
        var dialog = new RenameWindow(chat.Title) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        chat.PendingTitleRequest = null;
        chat.Title = dialog.NewTitle;
        TrySaveChat(chat);
        if (chat == _current) ChatTitle.Text = chat.DisplayTitle;
        RefreshSidebar();
    }

    private void DeleteChat_Click(object sender, RoutedEventArgs e)
    {
        if (ChatOf(sender) is not { } chat) return;
        if (MessageBox.Show(this, $"Delete \"{chat.Title}\"?", "Delete chat", MessageBoxButton.YesNo, MessageBoxImage.Warning)
            != MessageBoxResult.Yes) return;
        try
        {
            if (chat.IsTemporary) Relay.DiscardDraftImages(chat.Messages.SelectMany(message => message.Images));
            else ChatStore.Delete(chat);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, ex.Message, "Delete chat");
            return;
        }
        _chats.Remove(chat);
        if (chat == _current) ShowChat(CreateProjectChat());
    }

    // Re-sorts the list (pinned first, then newest) and redraws the rows.
    private void RefreshSidebar()
    {
        var sorted = ChatStore.Sort(_chats);
        _chats.Clear();
        foreach (var chat in sorted) _chats.Add(chat);
        ChatList.SelectedItem = _chats.Contains(_current) ? _current : null;
        NoMatchText.Visibility = ChatList.Items.Count == 0 && ChatFilterBox.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    // A failed save keeps the chat on screen and says why, instead of losing the answer.
    private void TrySaveChat(ChatSession chat)
    {
        try { SyncMessageTree(chat); ChatStore.Save(chat); }
        catch (CryptographicException ex)
        {
            HintText.Text = "Couldn't save the encrypted chat: " + ex.Message;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            HintText.Text = "Couldn't save the chat: " + ex.Message;
        }
    }

    private void RememberActiveChat(ChatSession chat)
    {
        if (chat.IsTemporary || settings.ActiveChatId == chat.Id) return;
        settings.ActiveChatId = chat.Id;
        PersistSettings();
    }

    // Called after a new message: updates the time, writes the file and moves the chat up the list.
    private void SaveCurrent()
    {
        _current.UpdatedAt = DateTime.Now;
        TrySaveChat(_current);
        RememberActiveChat(_current);
        if (!_chats.Contains(_current)) _chats.Add(_current);
        RefreshSidebar();
    }

    // ==================== Sending ====================

    private void Send_Click(object sender, RoutedEventArgs e) => _ = SendAsync();

    internal static List<RelayMessage> RequestMessages(List<ChatMessage> history, ChatMessage latest, bool noContext)
    {
        IEnumerable<ChatMessage> source = noContext ? [latest] :
            history.Skip(Math.Max(0, history.FindLastIndex(message => message.StartsFreshContext)));
        return source.Where(message => !message.IsError).Select(message => new RelayMessage
        {
            Role = message.Role,
            Content = TextMinifier.Minify(message.Content),
            Model = message.Model,
            Images = message.Images,
            Files = message.Files.Select(TextMinifier.Attachment).ToList(),
        }).ToList();
    }

    private async Task SendAsync(string? clipboardPrompt = null, ChatMessage? edited = null)
    {
        bool fromClipboard = clipboardPrompt != null;
        string originalText = clipboardPrompt ?? edited?.Content ?? InputBox.Text;
        string text = TextMinifier.Minify(originalText);
        if (panicRunning || _busy ||
            (text.Length == 0 && (fromClipboard || (_pendingImages.Count == 0 && _pendingFiles.Count == 0)))) return;
        bool noContext = !fromClipboard && NoContext.IsChecked == true;
        bool localOverview = !noContext && edited == null && (fromClipboard || (_pendingImages.Count == 0 && _pendingFiles.Count == 0)) &&
            AppKnowledgeBase.IsOverviewQuestion(text);
        if (!localOverview && !RelayCrypto.Enabled)
        {
            HintText.Text = "Configure the relay encryption key before sending a prompt.";
            return;
        }
        if (!localOverview && !Directory.Exists(AppPaths.DataDir))
        {
            if (fromClipboard)
            {
                HintText.Text = "Clipboard prompt not sent. The relay folder is offline.";
                return;
            }
            MessageBox.Show($"The Data folder can't be reached:\n{AppPaths.DataDir}\n\nCheck the drive, or set DataDir in settings.json.", "Offline");
            return;
        }

        string model = SelectedModel;
        if (model == "groq" && !fromClipboard && (edited?.Images.Count ?? _pendingImages.Count) > 0)
        {
            HintText.Text = "Groq GPT-OSS 20B accepts text only. Remove the image or switch providers.";
            return;
        }
        string modelTag = SelectedModelTag, effort = SelectedEffort;
        int maxTokens = SelectedMaxTokens;
        bool temporary = settings.TemporaryChats || _current.IsTemporary;
        if (!temporary && !fromClipboard)
        {
            try { Relay.PersistDraftImages(_pendingImages); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                HintText.Text = "Couldn't save attached images: " + error.Message;
                return;
            }
        }
        if (temporary && !_current.IsTemporary && (_current.Messages.Count > 0 || _chats.Contains(_current)))
            _current = CreateProjectChat();
        _current.IsTemporary = temporary;
        if (!temporary) LifetimeAnalytics.Initialize(_chats);
        (_current.ModelId, _current.Effort, _current.MaxTokens) = (modelTag, effort, maxTokens);
        var userMessage = new ChatMessage
        {
            Role = "user",
            Content = text.Length > 0 ? originalText : "(see the attachment)",
            Model = model,
            Images = edited?.Images ?? (fromClipboard ? [] : new List<string>(_pendingImages)),
            Files = edited?.Files ?? (fromClipboard ? [] : new List<FileAttachment>(_pendingFiles)),
        };
        _current.Model = model;
        if (_current.Messages.Count == 0 && _current.Title == "New chat") _current.Title = ChatTitler.FromPrompt(text.Length > 0 ? text : userMessage.Files.FirstOrDefault()?.Name ?? "Image");
        bool redactedSend = !fromClipboard && userMessage.Images.Any(_redactedDraftImages.Contains);
        userMessage.StartsFreshContext = redactedSend;
        bool continuation = edited == null && !temporary && !redactedSend && !noContext && _current.Messages.Count > 0;
        string? previousReplyId = continuation ? _current.Messages.LastOrDefault()?.RelayReplyId : null;
        _current.Messages.Add(userMessage);
        if (!fromClipboard)
        {
            if (noContext) NoContext.IsChecked = false;
            InputBox.Clear();
            ClearAttachments(discardImages: false);
        }
        ShowChat(_current);
        SaveCurrent();

        if (localOverview)
        {
            _current.Messages.Add(new ChatMessage { Role = "assistant", Model = "devrelay", Content = AppKnowledgeBase.Overview });
            AlertBanner.Visibility = Visibility.Collapsed;
            ShowChat(_current);
            SaveCurrent();
            _mini?.ShowSnippet(AppKnowledgeBase.Overview);
            LoadNextClip();
            if (IsVisible) InputBox.Focus();
            return;
        }

        var request = new RelayRequest
        {
            Id = temporary ? "temp_" + Relay.NewId() : Relay.NewId(),
            Temporary = temporary,
            AutoTitle = !temporary && !noContext && edited == null && _current.Messages.Count == 1 &&
                _current.Title == ChatTitler.FromPrompt(text.Length > 0 ? text : userMessage.Files.FirstOrDefault()?.Name ?? "Image"),
            AllowFallback = settings.AutoFallback,
            FallbackProvider = settings.PreferGeminiFallback ? "gemini" : "basic",
            AppContext = !noContext && settings.InjectKnowledge && AppKnowledgeBase.IsHelpQuestion(userMessage.Content)
                ? AppKnowledgeBase.Describe(settings.Hotkeys) : null,
            Provider = model,   // ktery CLI to dostane
            Model = modelTag,   // presne ktery model ma server pouzit (levny vs. drahy)
            Effort = effort,    // jak moc ma premyslet; mensi effort = min tokenu
            MaxTokens = maxTokens,
            ConversationId = temporary ? "" : _current.Id,
            SessionId = temporary || noContext ? "" : _current.Id,
            IsContinuation = continuation,
            PreviousReplyId = previousReplyId,
            Images = userMessage.Images,
            Messages = RequestMessages(_current.Messages, userMessage, noContext),
        };

        AlertBanner.Visibility = Visibility.Collapsed;
        SetBusy(true);
        _followTyping = true;
        var live = ShowThinking(model);
        RelayResponse response;
        using var cancellation = new CancellationTokenSource();
        relayCancellation = cancellation;
        _activeStopId = request.Id;
        if (temporary) _activeTemporaryRequest = request.Id;
        else sessionRequests.Add(request.Id);
        try
        {
            activeRelay = Relay.SendAsync(request, AnswerTimeout, cancellation.Token, piece =>
            {
                live.Append(piece);
                FollowTyping();
                string text = live.Text;
                _mini?.ShowSnippet(text.Length > 140 ? "…" + text[^140..] : text);
            }, () =>
            {
                StopRequestButton.IsEnabled = true;
                if (!temporary) { LifetimeAnalytics.RecordSent(modelTag); RememberModel(modelTag); }
            });
            response = await activeRelay;
            cancellation.Token.ThrowIfCancellationRequested();
            if (response.Status == "done") sessionRequests.Remove(request.Id);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            live.Stop();
            MessagesPanel.Children.Remove(live.Bubble);
            SetBusy(false);
            return;
        }
        catch (Exception ex)
        {
            response = new RelayResponse { Status = "error", Error = ex.Message };
        }
        finally
        {
            _activeStopId = null;
            relayCancellation = null;
            activeRelay = null;
            _activeTemporaryRequest = null;
        }
        live.Stop();
        SetBusy(false);
        if (response.Status == "canceled")
        {
            sessionRequests.Remove(request.Id);
            MessagesPanel.Children.Remove(live.Bubble);
            HintText.Text = "Request canceled.";
            _mini?.ShowSnippet("Request canceled.");
            return;
        }
        string streamed = live.Text;

        bool ok = response.Status == "done";
        if (!temporary && response.Usage is { } reportedUsage) LifetimeAnalytics.RecordUsage(reportedUsage, ProjectUsageName, EngineNames.Label(string.IsNullOrEmpty(response.Model) ? model : response.Model), userMessage.Images.Count + userMessage.Files.Count);
        if (!ok)
        {
            _pipErrorAt = System.Diagnostics.Stopwatch.GetTimestamp();
            ShowAlert(response.EngineStatus ?? "Error", model, response.Error ?? "Unknown error.");
        }
        var reply = new ChatMessage
        {
            Role = "assistant",
            Model = ok && response.Model is "basic" or "gemini" ? response.Model : model,
            // a failed answer keeps what had already arrived
            Content = ok ? response.Text : (streamed.Length > 0 ? streamed + "\n\n" : "") + $"**{response.EngineStatus ?? "Error"}:** {response.Error}",
            IsError = !ok,
            RelayReplyId = ok && !temporary && !noContext ? request.Id : null,
            ModelUsed = ok ? response.ModelUsed ?? modelTag : null,
            DurationMs = ok && response.DurationMs > 0 ? response.DurationMs : null,
            Usage = ok ? response.Usage : null, // presna cisla ze serveru, zadny odhad
            Images = ok ? response.SavedImages : [],
        };
        if (ok && request.AutoTitle) _current.PendingTitleRequest = request.Id;
        _current.Messages.Add(reply);
        SaveCurrent();
        double position = MessagesScroll.VerticalOffset;
        bool follow = _followTyping;
        // text that was already shown live isn't typed out a second time
        ShowChat(_current, ok && IsVisible && streamed.Length == 0 && response.Model != "basic" ? reply : null, follow);
        if (!follow) { MessagesScroll.ScrollToVerticalOffset(position); _latestPending = true; UpdateLatestBadge(); }
        _mini?.ShowSnippet(ok ? response.Text : response.Error ?? "Error");
        if (ok && !temporary) CacheAnswer(reply.Model ?? model, userMessage.Content, response.Text);
        LoadNextClip();
        if (IsVisible) InputBox.Focus();
    }

    // Amber = it will work again later (usage limit, timeout, no answer). Red = something needs fixing.
    private void ShowAlert(string status, string model, string detail)
    {
        bool temporary = status is "Limit reached" or "Timed out" || detail.StartsWith("No answer after");
        AlertBanner.Background = MessageRenderer.Brush(temporary ? "#4A3A12" : "#4A1E1E");
        AlertBanner.BorderBrush = Res(temporary ? "Amber" : "Red");
        AlertTitle.Text = $"{ModelName(model)}: {status}";
        string tip = status != "Not logged in" ? "" : Environment.NewLine + (model == "codex"
            ? "On the home PC, run: codex login"
            : "On the home PC, run claude and type /login.");
        AlertText.Text = detail + tip;
        AlertBanner.Visibility = Visibility.Visible;
        AlertBanner.BeginAnimation(OpacityProperty, Fade(0, 1, 150));
    }

    private void CloseAlert_Click(object sender, RoutedEventArgs e)
    {
        var fade = Fade(AlertBanner.Opacity, 0, 120);
        fade.Completed += (_, _) => AlertBanner.Visibility = Visibility.Collapsed;
        AlertBanner.BeginAnimation(OpacityProperty, fade);
    }

    private void CacheAnswer(string model, string question, string answer)
    {
        try { _history.Add(model, question, answer); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            HintText.Text = "Couldn't write the history cache: " + ex.Message;
        }
    }

    private static string MakeTitle(string text)
    {
        string line = text.Split('\n')[0].Trim();
        return line.Length > 48 ? line[..48] + "…" : line;
    }

    private void SetBusy(bool busy)
    {
        _busy = busy;
        SendButton.IsEnabled = !busy;
        StopRequestButton.Visibility = busy ? Visibility.Visible : Visibility.Collapsed;
        StopRequestButton.Content = "Stop";
        StopRequestButton.IsEnabled = false;
        UpdatePipDesk();
        NewChatButton.IsEnabled = !busy;
        ChatList.IsEnabled = !busy;
        CmbProvider.IsEnabled = CmbModel.IsEnabled = CmbMaxTokens.IsEnabled = !busy;
        CmbEffort.IsEnabled = !busy && SelectedModel is "claude" or "codex";
        BtnNewChat.IsEnabled = !busy;
        if (busy) _mini?.ShowSnippet($"{ModelName(SelectedModel)} is thinking…");
    }

    // A bubble with a running clock that fills with the answer; replaced by the finished message.
    private LiveReply ShowThinking(string model)
    {
        var live = new LiveReply(ModelName(model), () => _watcherState == WatcherState.Online);
        MessagesPanel.Children.Add(live.Bubble);
        MessagesScroll.ScrollToEnd();
        return live;
    }

    // ==================== Keyboard ====================

    private void InputBox_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Keyboard.Modifiers != ModifierKeys.None) return;
        e.Handled = true;
        _ = SendAsync();
    }

    // ==================== Screen snip (OCR) ====================

    private void Snip_Click(object sender, RoutedEventArgs e) => _ = SnipAsync();

    // The recognised text only goes into the input box. Nothing is sent until the user presses Send.
    private async Task SnipAsync()
    {
        // Not while a dialog is open: hiding its owner window would strand it.
        if (_snipping || Application.Current.Windows.OfType<Window>().Any(w => w is InjectWindow or RenameWindow)) return;
        _snipping = true;
        bool wasMini = _mini?.IsVisible == true;
        Window active = wasMini ? _mini! : this;
        try
        {
            active.Hide(); // so the app itself isn't in the picture
            await Task.Delay(250);
            var cropped = await SnipWindow.SelectAsync();
            active.Show();
            active.Activate();
            if (cropped == null) return;
            if (active.WindowState == WindowState.Minimized) active.WindowState = WindowState.Normal;

            string text = await ScreenText.ReadAsync(cropped);
            if (text.Length == 0)
            {
                HintText.Text = "No text was found in that area.";
                _mini?.ShowSnippet(HintText.Text);
                return;
            }

            if (wasMini)
            {
                _mini!.PutText(text);
                _mini.ShowSnippet("✔ Text Extracted. Check it, then press Enter.");
            }
            else
            {
                InputBox.Text = InputBox.Text.Length == 0 ? text : InputBox.Text + Environment.NewLine + text;
                InputBox.CaretIndex = InputBox.Text.Length;
                InputBox.Focus();
                HintText.Text = "✔ Text Extracted. Check it, then press Send.";
            }
        }
        catch (Exception ex)
        {
            active.Show();
            MessageBox.Show(ex.Message, "Screen snip");
        }
        finally
        {
            _snipping = false;
        }
    }

    // ==================== Mini-widget ====================

    private void Mini_Click(object sender, RoutedEventArgs e) => ShowMini();

    private MiniWindow CreateMini()
    {
        var mini = new MiniWindow();
        mini.ExpandRequested += ShowFull;
        // The pill's ✕ says "Close the app": exit even when closing the main window would only hide it.
        mini.ExitRequested += () => { exitRequested = true; Close(); };
        mini.Closing += (_, e) =>
        {
            if (_exiting) return;
            e.Cancel = true; // Alt+F4 on the pill expands instead
            ShowFull();
        };
        mini.Submitted += text =>
        {
            if (_busy) return;
            string draft = InputBox.Text;
            InputBox.Text = text;
            _ = SendAsync(); // reads and clears the box before it first waits
            if (_busy) mini.ClearPrompt(); // keep the text in the pill if nothing was sent
            InputBox.Text = draft;
        };
        return mini;
    }

    private void ShowMini()
    {
        _mini ??= CreateMini();
        var last = _current.Messages.LastOrDefault(m => m.Role == "assistant");
        _mini.ShowSnippet(last?.Content ?? "Click here to open the full window.");
        _mini.Show();
        RefreshStatus();
        Hide();
    }

    private void ShowFull()
    {
        _mini?.Hide();
        Show();
        Activate();
        InputBox.Focus();
    }

    // ==================== Offline history ====================

    private void History_Click(object sender, RoutedEventArgs e)
    {
        HistoryOverlay.Visibility = Visibility.Visible;
        HistorySearch.Clear();
        FillHistory();
        HistorySearch.Focus();
    }

    private void CloseHistory_Click(object sender, RoutedEventArgs e) => HistoryOverlay.Visibility = Visibility.Collapsed;
    private void HistorySearch_Changed(object sender, TextChangedEventArgs e) => FillHistory();

    private void FillHistory()
    {
        HistoryResults.Children.Clear();
        var results = _history.Search(HistorySearch.Text);
        if (results.Count == 0)
        {
            HistoryResults.Children.Add(new TextBlock { Text = "No saved answers match.", Foreground = Res("SubtleText") });
            return;
        }
        foreach (var entry in results)
        {
            var answer = MessageRenderer.Build(new ChatMessage { Role = "assistant", Model = entry.Model, Content = entry.Answer, Time = entry.Time });
            HistoryResults.Children.Add(new Expander
            {
                Header = new TextBlock { Text = $"{entry.Time:dd.MM HH:mm}  ·  {MakeTitle(entry.Question)}", Foreground = Res("Text") },
                Content = answer,
                Margin = new Thickness(0, 0, 0, 8),
            });
        }
    }

    // ==================== Help & Quick-Guide ====================

    private static readonly (string Title, string How, string What)[] Guide =
    {
        ("Provider, Model, Effort", "Toolbar under the message box", "Choose Claude Code or Codex, a model, a reasoning effort and an answer length. Switching keeps the current conversation. + New Chat starts over."),
        ("Screen Snip OCR", "Alt + S, or the Snip button", "Drag over text anywhere, across all monitors. The text lands in the input box for you to check and send. Esc cancels."),
        (@"Inject to X:\", "Button on every code block", @"Saves the code to X:\, X:\Roblox\, X:\Projects\ or a folder you choose. Before replacing a file, shows old and new side by side."),
        ("Mini-Widget", "Mini button", "Small always-on-top bar in the screen corner. Type and press Enter. Click it or Expand to go back."),
        ("Answer History", "History button", "Searches past answers stored on this PC. Works when HomeServer is offline."),
        ("Attachments", "Drag and drop, Ctrl + V, or Attach", "Pictures and text/code files (up to 200 KB). Each shows as a chip above the input box; ✕ removes it."),
        ("Copy", "Copy on a message, Copy Code on a code block", "Puts the raw text on the clipboard."),
        ("Chat search", "Box above the saved chats", "Filters by title, date, message text or file name."),
        ("Context bar", "Bottom of the sidebar", "Rough size of this conversation. HomeServer replays at most the last 20 messages."),
        ("Usage & Quota", "Button in the sidebar", "Today's tokens, requests and last status for each AI."),
        ("Saved chats", "Right-click a chat in the sidebar", "Pin to Top, Rename Chat or Delete Chat. Pinned chats stay above the rest."),
        ("Typing effect", "Click a typing answer", "New answers appear word by word. A click shows the whole answer at once."),
        ("Encryption", "appsettings.json here, .env on the home PC", "With the same key on both sides, messages, answers and pictures in the shared folder are AES-256 encrypted."),
        ("Status light", "Bottom of the sidebar", "Green: Watcher Online. Amber: drive reachable, HomeServer not running. Red: Offline."),
        ("Sending", "Enter / Shift + Enter", "Send, or start a new line."),
    };

    private void Help_Click(object sender, RoutedEventArgs e) => ShowHelp();

    private void ShowHelp()
    {
        if (HelpItems.Children.Count == 0)
        {
            foreach (var item in Guide)
            {
                var card = new StackPanel();
                card.Children.Add(new TextBlock { Text = item.Title, Foreground = Res("Text"), FontWeight = FontWeights.Bold, FontSize = 14 });
                card.Children.Add(new TextBlock { Text = item.How, Foreground = Res("AccentHover"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 2) });
                card.Children.Add(new TextBlock { Text = item.What, Foreground = Res("SubtleText"), FontSize = 12, TextWrapping = TextWrapping.Wrap });
                HelpItems.Children.Add(new Border
                {
                    Child = card,
                    Background = Res("CardBg"),
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(12, 8, 12, 9),
                    Margin = new Thickness(0, 0, 0, 8),
                });
            }
        }
        HelpOverlay.Visibility = Visibility.Visible;
        HelpSlide.BeginAnimation(TranslateTransform.XProperty,
            new DoubleAnimation(430, 0, TimeSpan.FromMilliseconds(220)) { EasingFunction = new QuadraticEase() });
    }

    private void CloseHelp_Click(object sender, RoutedEventArgs e) => HelpOverlay.Visibility = Visibility.Collapsed;
    private void HelpOverlay_MouseDown(object sender, MouseButtonEventArgs e) => HelpOverlay.Visibility = Visibility.Collapsed;

    // ==================== Heartbeat and CLI badges ====================

    // The check runs in the background: on an unreachable network drive it can take many seconds.
    private long lastStatusRead;

    private async void RefreshStatus()
    {
        if (_checkingStatus)
        {
            if (_watcherState == WatcherState.Online &&
                System.Diagnostics.Stopwatch.GetElapsedTime(lastStatusRead) >= StatusReader.Lease)
                DisplayStatus(WatcherState.Offline);
            return;
        }
        _checkingStatus = true;
        WatcherState state;
        try { state = await Task.Run(_status.Check); }
        finally { _checkingStatus = false; }
        lastStatusRead = System.Diagnostics.Stopwatch.GetTimestamp();
        DisplayStatus(state);
    }

    private void DisplayStatus(WatcherState state)
    {
        _watcherState = state;
        var (target, label) = state switch
        {
            WatcherState.Online => (Res("Green"), "Watcher Online"),
            WatcherState.DriveOnly => (Res("Amber"), "Drive Only"),
            _ => (Res("Red"), "Offline"),
        };

        WatcherText.Text = label;
        string? health = WatcherHealthService.Describe(state == WatcherState.Online ? _status.LastHeartbeat : null);
        WatcherHealthText.Text = health ?? "";
        WatcherHealthText.Visibility = health == null ? Visibility.Collapsed : Visibility.Visible;
        UpdatePipDesk();
        GeminiProvider.IsEnabled = state == WatcherState.Online && _status.LastHeartbeat?.Engines?.Gemini == true;
        GroqProvider.IsEnabled = state == WatcherState.Online && _status.LastHeartbeat?.Engines?.Groq == true;
        if (target is SolidColorBrush destination && (WatcherDot.Fill is not SolidColorBrush current || current.Color != destination.Color))
        {
            var brush = new SolidColorBrush(destination.Color);
            if (WatcherDot.Fill is SolidColorBrush previous)
                brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(previous.Color, destination.Color, TimeSpan.FromMilliseconds(180)));
            WatcherDot.Fill = brush;
        }
        _mini?.SetStatus(target, $"{WatcherText.Text} · {ModelName(SelectedModel)}");

        var processes = state == WatcherState.Online ? _status.LastHeartbeat?.Processes : null;
        if (processes is { CheckOk: false }) processes = null; // show Unknown rather than a false Idle
        SetBadge(ClaudeDot, ClaudeText, processes?.ClaudeActive);
        SetBadge(CodexDot, CodexText, processes?.CodexActive);
        ShowServerWarnings(state == WatcherState.Online ? _status.LastHeartbeat : null);

        if (UsageOverlay.Visibility == Visibility.Visible) RefreshUsage();
    }

    private void SetBadge(Ellipse dot, TextBlock text, bool? running)
    {
        dot.Fill = running == true ? Res("Green") : Res("Idle");
        text.Text = running switch { true => "Running", false => "Idle", null => "Unknown" };
    }

    private Brush Res(string key) => (Brush)FindResource(key);

    // ==================== Usage & Quota panel ====================

    private void Usage_Click(object sender, RoutedEventArgs e)
    {
        RefreshUsage();
        UsageOverlay.Visibility = Visibility.Visible;
    }

    private void CloseUsage_Click(object sender, RoutedEventArgs e) => UsageOverlay.Visibility = Visibility.Collapsed;
    private void RefreshUsage_Click(object sender, RoutedEventArgs e) => RefreshUsage();
    private void UsageOverlay_MouseDown(object sender, MouseButtonEventArgs e) => UsageOverlay.Visibility = Visibility.Collapsed;
    private void UsageCard_MouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true; // clicks inside the card don't close it

    private void RefreshUsage()
    {
        var lifetime = LifetimeAnalytics.Read(_chats);
        LifetimeSummary.Text = lifetime == null ? "Lifetime data is unavailable on this PC." :
            $"{lifetime.Messages:N0} messages  ·  {lifetime.Tokens:N0} reported tokens  ({lifetime.Input:N0} in / {lifetime.Output:N0} out)";
        LifetimeModels.Text = lifetime == null ? "" : string.Join("  ·  ", lifetime.Models
            .OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key).Take(3)
            .Select(entry => $"{entry.Key}: {entry.Value:N0}")) +
            "\nIncludes saved history and future regular requests on this PC. Temporary chats are excluded.";
        var usage = _status.ReadUsage();
        UsageDate.Text = usage == null
            ? $"No usage.json yet in {AppPaths.DataDir}. Start HomeServer to create it."
            : $"{(usage.Date == DateTime.Now.ToString("yyyy-MM-dd") ? "Today" : "Last active day")} ({usage.Date}) · read from {AppPaths.UsageFile}";
        FillUsage(ClaudeUsagePanel, "Claude Code", usage?.Claude);
        FillUsage(CodexUsagePanel, "ChatGPT Codex", usage?.Codex);
    }

    private void FillUsage(StackPanel panel, string name, EngineUsage? u)
    {
        panel.Children.Clear();
        panel.Children.Add(new TextBlock { Text = name, Foreground = Res("Text"), FontSize = 15, FontWeight = FontWeights.Bold });

        string status = u?.Status ?? "Unknown";
        Brush pill = status switch { "OK" => Res("Green"), "Unknown" => Res("Idle"), "Limit reached" => Res("Amber"), _ => Res("Red") };
        panel.Children.Add(new Border
        {
            Background = pill,
            CornerRadius = new CornerRadius(9),
            Padding = new Thickness(9, 2, 9, 2),
            Margin = new Thickness(0, 6, 0, 10),
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = status, Foreground = Brushes.Black, FontWeight = FontWeights.SemiBold, FontSize = 12 },
        });
        if (u == null) return;

        AddRow(panel, "Used today", u.UsageToday);
        AddRow(panel, "Input tokens", u.InputTokens.ToString("N0"));
        AddRow(panel, "Output tokens", u.OutputTokens.ToString("N0"));
        AddRow(panel, "Requests / errors", $"{u.Requests} / {u.Errors}");
        if (u.CostUsd > 0) AddRow(panel, "Cost (CLI estimate)", $"${u.CostUsd:0.0000}");
        AddRow(panel, "Last used", u.LastUsed is long ms ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime.ToString("HH:mm:ss") : "-");
        AddRow(panel, "CLI installed", u.CliFound ? "Yes" : "No");
        if (!string.IsNullOrEmpty(u.LastError))
        {
            panel.Children.Add(new TextBlock
            {
                Text = "Last error: " + u.LastError,
                Foreground = Res("SubtleText"),
                FontSize = 11,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 8, 0, 0),
            });
        }
    }

    private void AddRow(StackPanel panel, string label, string value)
    {
        var row = new Grid { Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(new TextBlock { Text = label, Foreground = Res("SubtleText") });
        row.Children.Add(new TextBlock { Text = value, Foreground = Res("Text"), HorizontalAlignment = HorizontalAlignment.Right });
        panel.Children.Add(row);
    }
}
