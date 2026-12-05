using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class MainWindow
{
    private sealed record ConsoleCommand(string Name, string Usage, string Description, Func<string[], string?> Run,
        int Min = 0, int Max = 0, bool RequiresIdle = false);

    private ConsoleCommand[]? _consoleCommands;
    private readonly List<string> _consoleHistory = [];
    private int _consoleHistoryIndex;
    private string _consoleDraft = "";
    private double _consoleHeight = 250;
    private ChatSession[] _consoleChats = [];
    private string? _consoleProjectId;

    private ConsoleCommand[] Commands => _consoleCommands ??=
    [
        new("help", "help [command]", "Show available commands or command usage.", ConsoleHelp, 0, 2),
        new("status", "status", "Show HomeServer state and the selected model.", _ => ConsoleStatus()),
        new("chat new", "chat new", "Start a new chat.", _ => ConsoleNewChat(), RequiresIdle: true),
        new("chat list", "chat list [search]", "List saved chats in this workspace.", ConsoleChatList, 0, 1),
        new("chat open", "chat open <number>", "Open a chat from the last list.", ConsoleOpenChat, 1, 1, true),
        new("draft status", "draft status", "Show draft size, attachments and estimated tokens.", _ =>
            $"{InputBox.Text.Length:N0} characters · {_pendingImages.Count + _pendingFiles.Count:N0} attachments · ~{TextMinifier.EstimateTokens(InputBox.Text):N0} tokens"),
        new("draft clear", "draft clear", "Clear draft text after confirmation.", _ => ConsoleClearDraft(), RequiresIdle: true),
        new("context status", "context status", "Show whether the next prompt uses context.", _ => ConsoleContext()),
        new("context off", "context off", "Send the next prompt without context.", _ => ConsoleContext(true), RequiresIdle: true),
        new("context on", "context on", "Use context on the next prompt.", _ => ConsoleContext(false), RequiresIdle: true),
        new("model list", "model list", "List available model IDs.", _ => string.Join("\n", AvailableModels().Select(model => $"{model.Tag}  ·  {model}"))),
        new("model current", "model current", "Show model, effort and response length.", _ =>
            $"{ModelName(SelectedModel)} · {SelectedModelTag} · {(SelectedModel is "claude" or "codex" ? SelectedEffort : "effort unavailable")} · {SelectedMaxTokens:N0} max response tokens"),
        new("model use", "model use <model-id>", "Select an available model.", ConsoleUseModel, 1, 1, true),
        new("project list", "project list", "List configured workspaces.", _ => string.Join("\n", _projects.Select(project =>
            ReferenceEquals(project, CurrentProject ?? _general) ? $"• {project.Name} (active)" : $"  {project.Name}"))),
        new("project current", "project current", "Show the active workspace and folder.", _ =>
            $"{CurrentProject?.Name ?? "General"} · {CurrentProject?.Folder ?? "No folder configured"}"),
        new("files", "files", "Open the workspace file browser.", _ => ConsoleAction(FilesClick)),
        new("attachments list", "attachments list", "List attachments in the current draft.", _ => ConsoleAttachments()),
        new("attachments open", "attachments open <number>", "Preview a draft image.", ConsoleOpenAttachment, 1, 1),
        new("usage", "usage", "Show lifetime messages, input/output tokens and top model.", _ => ConsoleUsage()),
        new("usage last", "usage last", "Show reported tokens for the latest reply.", _ => ConsoleLastUsage()),
        new("jump", "jump", "Jump to the latest chat message.", _ => ConsoleAction(LatestClick)),
        new("robot help", "robot help", "List Pip's playable animations.", _ => ConsoleRobotHelp()),
        new("robot", "robot <animation> [count]", "Play a Pip animation (default: once).", ConsoleRobot, 1, 2),
        new("settings", "settings", "Open Settings.", _ => ConsoleAction(SettingsClick)),
        new("focus input", "focus input", "Focus the chat composer.", _ => { InputBox.Focus(); return null; }),
        new("clearall", "clearall", "Delete all chats and searchable history after confirmation.", _ => ConsoleClearAll(), RequiresIdle: true),
        new("clear", "clear", "Clear console output.", _ => { ConsoleOutput.Clear(); return null; }),
        new("hide", "hide", "Close the console panel.", _ => { HideConsole(); return null; }),
    ];

    private void AppConsole_Click(object sender, RoutedEventArgs e)
    {
        if (ConsolePanel.IsVisible) { HideConsole(); return; }
        ConsolePanel.Visibility = ConsoleSplitter.Visibility = Visibility.Visible;
        ConsoleRow.Height = new GridLength(Math.Clamp(_consoleHeight, 135, Math.Max(135, ActualHeight - 325)));
        if (ConsoleOutput.Text.Length == 0) WriteConsole("Type help to list commands.");
        ConsoleInput.Focus();
    }

    private void ResizeConsole(object sender, DragDeltaEventArgs e)
    {
        _consoleHeight = Math.Clamp(ConsoleRow.ActualHeight - e.VerticalChange, 135, Math.Max(135, ActualHeight - 325));
        ConsoleRow.Height = new GridLength(_consoleHeight);
    }

    private void HideConsole_Click(object sender, RoutedEventArgs e) => HideConsole();

    private void HideConsole()
    {
        ConsolePanel.Visibility = ConsoleSplitter.Visibility = Visibility.Collapsed;
        ConsoleRow.Height = new GridLength(0);
        InputBox.Focus();
    }

    private void ConsoleInput_KeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Enter:
                string input = ConsoleInput.Text.Trim();
                SetConsoleInput("");
                if (input.Length > 0) RunConsole(input);
                break;
            case Key.Up:
                if (_consoleHistoryIndex == _consoleHistory.Count) _consoleDraft = ConsoleInput.Text;
                MoveConsoleHistory(-1);
                break;
            case Key.Down:
                MoveConsoleHistory(1);
                break;
            case Key.Tab when Keyboard.Modifiers == ModifierKeys.None:
                CompleteConsole();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void SetConsoleInput(string text)
    {
        ConsoleInput.Text = text;
        ConsoleInput.CaretIndex = text.Length;
    }

    private void MoveConsoleHistory(int change)
    {
        _consoleHistoryIndex = Math.Clamp(_consoleHistoryIndex + change, 0, _consoleHistory.Count);
        SetConsoleInput(_consoleHistoryIndex == _consoleHistory.Count ? _consoleDraft : _consoleHistory[_consoleHistoryIndex]);
    }

    private void CompleteConsole()
    {
        string prefix = ConsoleInput.Text.TrimStart();
        IEnumerable<string> options = Commands.Select(command => command.Name);
        if (prefix.StartsWith("model use ", StringComparison.OrdinalIgnoreCase))
            options = AvailableModels().Select(model => "model use " + (model.Tag.Any(char.IsWhiteSpace) ? $"\"{model.Tag}\"" : model.Tag));
        else if (prefix.StartsWith("robot ", StringComparison.OrdinalIgnoreCase))
            options = PipAnimationNames.Select(name => "robot " + name).Prepend("robot help");
        else if (prefix.StartsWith("help ", StringComparison.OrdinalIgnoreCase))
            options = options.Select(name => "help " + name);

        var matches = options.Where(name => name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).Distinct().ToArray();
        if (matches.Length == 1) SetConsoleInput(matches[0] + " ");
        else if (matches.Length > 1) WriteConsole(string.Join("  ·  ", matches));
    }

    private void RunConsole(string input)
    {
        if (_consoleHistory.LastOrDefault() != input) _consoleHistory.Add(input);
        if (_consoleHistory.Count > 100) _consoleHistory.RemoveAt(0);
        _consoleHistoryIndex = _consoleHistory.Count;
        _consoleDraft = "";
        WriteConsole("> " + input);
        var words = ParseConsoleWords(input);
        if (words is null || words.Length == 0)
        {
            WriteConsole("Enter a command and close any quoted arguments. Type help for examples.");
            return;
        }

        string fullName = string.Join(" ", words.Take(2));
        var command = Commands.FirstOrDefault(entry => entry.Name.Equals(fullName, StringComparison.OrdinalIgnoreCase))
            ?? Commands.FirstOrDefault(entry => entry.Name.Equals(words[0], StringComparison.OrdinalIgnoreCase));
        if (command == null)
        {
            var suggestion = Commands.MinBy(entry => CommandDistance(fullName.ToLowerInvariant(), entry.Name));
            WriteConsole($"Unknown command. Did you mean {suggestion?.Name}? Type help to see all commands.");
            return;
        }

        string[] args = words.Skip(command.Name.Contains(' ') ? 2 : 1).ToArray();
        if (args.Length < command.Min || args.Length > command.Max) WriteConsole("Usage  " + command.Usage);
        else if (command.RequiresIdle && _busy) WriteConsole("Wait for the current request to finish.");
        else if (command.Run(args) is { } output) WriteConsole(output);
    }

    private static string[]? ParseConsoleWords(string input)
    {
        var words = new List<string>();
        var word = new System.Text.StringBuilder();
        bool quoted = false;
        bool started = false;
        foreach (char character in input)
        {
            if (character == '"') { quoted = !quoted; started = true; }
            else if (!quoted && char.IsWhiteSpace(character))
            {
                if (!started) continue;
                words.Add(word.ToString());
                word.Clear();
                started = false;
            }
            else { word.Append(character); started = true; }
        }
        if (quoted) return null;
        if (started) words.Add(word.ToString());
        return words.ToArray();
    }

    private static int CommandDistance(string input, string name)
    {
        var row = Enumerable.Range(0, name.Length + 1).ToArray();
        for (int i = 0; i < input.Length; i++)
        {
            int diagonal = row[0]++;
            for (int j = 0; j < name.Length; j++)
            {
                int above = row[j + 1];
                row[j + 1] = Math.Min(Math.Min(row[j], above) + 1, diagonal + (input[i] == name[j] ? 0 : 1));
                diagonal = above;
            }
        }
        return row[^1];
    }

    private void WriteConsole(string text)
    {
        if (ConsoleOutput.Text.Length > 80_000) ConsoleOutput.Clear();
        ConsoleOutput.AppendText((ConsoleOutput.Text.Length > 0 ? Environment.NewLine : "") + text);
        ConsoleOutput.ScrollToEnd();
    }

    private string ConsoleHelp(string[] args)
    {
        string query = string.Join(" ", args);
        var entries = Commands.Where(command => args.Length == 0 ||
            command.Name.Equals(query, StringComparison.OrdinalIgnoreCase) ||
            command.Name.StartsWith(query + " ", StringComparison.OrdinalIgnoreCase));
        string result = string.Join("\n", entries.Select(command => $"{command.Usage,-28} {command.Description}"));
        return result.Length == 0 ? "No help for that command. Type help to see all commands." : result;
    }

    private string ConsoleStatus()
    {
        long? timestamp = _status.LastHeartbeat?.Timestamp;
        string heartbeat = timestamp is > 0 and <= 253402300799999
            ? DateTimeOffset.FromUnixTimeMilliseconds(timestamp.Value).ToLocalTime().ToString("g")
            : "No heartbeat available";
        string? health = WatcherHealthService.Describe(_watcherState == WatcherState.Online ? _status.LastHeartbeat : null);
        return $"HomeServer  {WatcherText.Text}{(health == null ? "" : Environment.NewLine + health)}\nLast heartbeat  {heartbeat}\nSelected model  {ModelName(SelectedModel)} · {SelectedModelTag}";
    }

    private string ConsoleNewChat()
    {
        NewChat_Click(ConsoleInput, new RoutedEventArgs());
        ConsoleInput.Focus();
        return "New chat opened.";
    }

    private string ConsoleChatList(string[] args)
    {
        _consoleProjectId = CurrentProject?.Id;
        string query = args.FirstOrDefault() ?? "";
        _consoleChats = _chats.Where(chat => (chat.ProjectId ?? "") == (_consoleProjectId ?? "") &&
            ChatSearch.Matches(chat, query))
            .OrderByDescending(chat => chat.IsPinned).ThenByDescending(chat => chat.UpdatedAt).Take(100).ToArray();
        return _consoleChats.Length == 0 ? "No matching saved chats." :
            string.Join("\n", _consoleChats.Select((chat, index) => $"{index + 1,3}  {chat.Title}"));
    }

    private string ConsoleOpenChat(string[] args)
    {
        if (_consoleProjectId != CurrentProject?.Id || !int.TryParse(args[0], out int number) ||
            number < 1 || number > _consoleChats.Length || !_chats.Contains(_consoleChats[number - 1]))
            return "Run chat list and choose a current result number.";
        var chat = _consoleChats[number - 1];
        ShowChat(chat);
        if (ChatList.Items.Contains(chat)) ChatList.SelectedItem = chat;
        else ChatList.SelectedItem = null;
        RememberActiveChat(chat);
        return $"Opened {chat.Title}.";
    }

    private string ConsoleClearAll()
    {
        if (panicRunning) return "Wait for the current cleanup to finish.";
        if (MessageBox.Show(this, "Permanently delete all chats from every workspace and clear searchable history?",
                "Delete all chats", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return "Chats kept.";
        return DeleteAllConsoleChats();
    }

    private string DeleteAllConsoleChats()
    {
        string[] files;
        try { files = Directory.GetFiles(ChatStore.Folder, "chat_*.json"); }
        catch (DirectoryNotFoundException) when (!Directory.Exists(AppPaths.Root))
        { return "Could not reach the workspace. No chats were deleted."; }
        catch (DirectoryNotFoundException) { files = []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { return "Could not list saved chats: " + ex.Message; }

        var failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int deleted = 0;
        foreach (string file in files)
        {
            string id = Path.GetFileNameWithoutExtension(file)[5..];
            if (!Guid.TryParse(id, out _)) continue;
            try
            {
                FileRetry.Run(() => File.Delete(file));
                deleted++;
                StudyDeck.Delete(id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { failed.Add(id); }
        }

        string? historyError = null;
        try { _history.Clear(); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { historyError = ex.Message; }

        _consoleChats = [];
        HistoryOverlay.Visibility = Visibility.Collapsed;
        HistorySearch.Clear();
        ChatList.SelectedItem = null;
        foreach (var chat in _chats.Where(chat => !failed.Contains(chat.Id)).ToArray()) _chats.Remove(chat);
        if (!failed.Contains(_current.Id))
        {
            if (_current.IsTemporary) Relay.DiscardDraftImages(_current.Messages.SelectMany(message => message.Images));
            ShowChat(CreateProjectChat());
            RememberActiveChat(_current);
        }
        RefreshSidebar();

        string result = $"Deleted {deleted:N0} saved chat file(s).";
        if (failed.Count > 0) result += $" {failed.Count:N0} chat file(s) could not be deleted.";
        if (historyError != null) result += " Could not clear searchable history: " + historyError;
        return result;
    }

    private string ConsoleClearDraft()
    {
        if (InputBox.Text.Length == 0) return "The draft is already empty.";
        if (MessageBox.Show(this, "Clear the draft text?", "App Console", MessageBoxButton.YesNo,
            MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return "Draft kept.";
        InputBox.Clear();
        return "Draft text cleared.";
    }

    private string ConsoleContext(bool? noContext = null)
    {
        if (noContext.HasValue) NoContext.IsChecked = noContext.Value;
        return NoContext.IsChecked == true ? "Context off for the next send." : "Context on for the next send.";
    }

    private string ConsoleUseModel(string[] args)
    {
        var model = AvailableModels().FirstOrDefault(item => item.Tag.Equals(args[0], StringComparison.OrdinalIgnoreCase));
        if (model == null) return "Model unavailable. Run model list to see valid IDs.";
        SelectModelChoice(model);
        return $"Selected {model}.";
    }

    private string ConsoleAttachments()
    {
        var names = _pendingImages.Concat(_pendingFiles.Select(file => file.Name)).ToArray();
        return names.Length == 0 ? "The draft has no attachments." :
            string.Join("\n", names.Select((name, index) => $"{index + 1,3}  {name}"));
    }

    private string? ConsoleOpenAttachment(string[] args)
    {
        if (!int.TryParse(args[0], out int number) || number < 1 || number > _pendingImages.Count + _pendingFiles.Count)
            return "Run attachments list and choose a current attachment number.";
        if (number > _pendingImages.Count) return "Preview is available for image attachments.";
        string name = _pendingImages[number - 1];
        if (!Relay.IsViewableImage(name)) return "This image is unavailable for preview.";
        OpenChatImage(name, inDraft: true);
        return null;
    }

    private string ConsoleUsage()
    {
        var usage = LifetimeAnalytics.Read(_chats);
        if (usage == null) return "Lifetime usage unavailable.";
        string? top = usage.Models.OrderByDescending(entry => entry.Value).ThenBy(entry => entry.Key).FirstOrDefault().Key;
        return $"Messages  {usage.Messages:N0}\nInput tokens  {usage.Input:N0}\nOutput tokens  {usage.Output:N0}\nMost-used model  {top ?? "None yet"}";
    }

    private string ConsoleLastUsage()
    {
        var reply = _current.Messages.LastOrDefault(message => message.Role == "assistant");
        return reply?.Usage is { } usage
            ? $"Latest reply  {reply.ModelUsed ?? ModelName(reply.Model ?? SelectedModel)}\nInput tokens  {usage.InputTokens:N0}\nOutput tokens  {usage.OutputTokens:N0}"
            : "The latest reply has no reported token counts.";
    }

    private string? ConsoleAction(RoutedEventHandler action)
    {
        action(ConsoleInput, new RoutedEventArgs());
        return null;
    }
}
