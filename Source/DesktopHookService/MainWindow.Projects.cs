using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using DesktopHookService.Services;

namespace DesktopHookService;

public partial class MainWindow
{
    private readonly ObservableCollection<ProjectWorkspace> _projects = [];
    private readonly ProjectWorkspace _general = new() { Id = "", Name = "General" };
    private ProjectWorkspace? _project;
    private bool _changingProject;
    private bool _projectsAvailable = true;
    private ProjectWorkspace? CurrentProject => _project;

    private void InitializeProjects()
    {
        _projects.Add(_general);
        try
        {
            foreach (var project in ProjectStore.Load()) _projects.Add(project);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            _projectsAvailable = false;
            Loaded += (_, _) => HintText.Text = "Project profiles could not be read: " + e.Message;
        }
        _changingProject = true;
        ProjectPicker.ItemsSource = _projects;
        ProjectPicker.SelectedItem = _general;
        _changingProject = false;
    }

    private ChatSession CreateProjectChat() => new()
    {
        ProjectId = CurrentProject?.Id,
        Model = CurrentProject?.Model ?? SelectedModel,
        ModelId = CurrentProject?.ModelTag,
        Effort = CurrentProject?.Effort,
        MaxTokens = CurrentProject?.MaxTokens ?? 300,
    };

    private void ProjectPicker_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_changingProject || ProjectPicker.SelectedItem is not ProjectWorkspace selected) return;
        if (IsLoaded && (_busy || (HasProjectDraft() && MessageBox.Show(this,
                "Discard the current draft and switch projects?", "Switch project", MessageBoxButton.YesNo) != MessageBoxResult.Yes)))
        {
            _changingProject = true;
            ProjectPicker.SelectedItem = CurrentProject ?? _general;
            _changingProject = false;
            return;
        }
        _project = selected == _general ? null : selected;
        _consoleChats = [];
        if (!IsLoaded) return;
        InputBox.Clear();
        ClearAttachments();
        ChatList.SelectedItem = null;
        ChatView.Refresh();
        var recent = _chats.Where(chat => (chat.ProjectId ?? "") == (_project?.Id ?? ""))
            .MaxBy(chat => chat.UpdatedAt);
        ShowChat(settings.TemporaryChats ? CreateProjectChat() : recent ?? CreateProjectChat());
        if (ChatList.Items.Contains(_current)) ChatList.SelectedItem = _current;
        RememberActiveChat(_current);
    }

    private bool HasProjectDraft() => InputBox.Text.Length > 0 || _pendingFiles.Count > 0 || _pendingImages.Count > 0;

    private void ProjectMenu_Click(object sender, RoutedEventArgs e)
    {
        if (_busy || sender is not Button button) return;
        var menu = new ContextMenu { PlacementTarget = button, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        void Item(string label, Action action)
        {
            var item = new MenuItem { Header = label };
            item.Click += (_, _) => RunProjectAction(action);
            menu.Items.Add(item);
        }

        Item("Open project folder…", OpenProject);
        if (CurrentProject is { } project)
        {
            Item("Save current model as default", () =>
            {
                project.Model = SelectedModel;
                project.ModelTag = SelectedModelTag;
                project.Effort = SelectedEffort;
                project.MaxTokens = SelectedMaxTokens;
                SaveProjects();
                HintText.Text = "Project model default saved.";
            });
            Item("Pin text or code files…", () => PinProjectFiles(project));
            Item("Attach instructions and pinned files to draft", () => AttachProjectContext(project));
            if (project.Pins.Count > 0) menu.Items.Add(new Separator());
            foreach (string pin in project.Pins.ToArray())
                Item($"Unpin {pin}", () => { project.Pins.Remove(pin); SaveProjects(); });
        }
        menu.IsOpen = true;
    }

    private void RunProjectAction(Action action)
    {
        if (!_projectsAvailable) { HintText.Text = "Project profiles are unavailable."; return; }
        try { action(); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ArgumentException or JsonException)
        { HintText.Text = "Project action failed: " + e.Message; }
    }

    private void OpenProject()
    {
        var dialog = new OpenFolderDialog { Title = "Open a project folder" };
        if (dialog.ShowDialog(this) != true) return;
        string folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(dialog.FolderName));
        var project = _projects.FirstOrDefault(p => string.Equals(p.Folder, folder, StringComparison.OrdinalIgnoreCase));
        if (project == null)
        {
            string name = Path.GetFileName(folder);
            project = new ProjectWorkspace
            {
                Folder = folder, Name = string.IsNullOrEmpty(name) ? folder : name,
                Model = SelectedModel, ModelTag = SelectedModelTag, Effort = SelectedEffort, MaxTokens = SelectedMaxTokens,
            };
            _projects.Add(project);
            try { SaveProjects(); }
            catch { _projects.Remove(project); throw; }
        }
        ProjectPicker.SelectedItem = project;
    }

    private void PinProjectFiles(ProjectWorkspace project)
    {
        var dialog = new OpenFileDialog { Title = "Pin project files", InitialDirectory = project.Folder, Multiselect = true };
        if (dialog.ShowDialog(this) != true) return;
        var files = dialog.FileNames.Where(file => ProjectStore.IsInside(project.Folder, file) && AttachmentReader.IsText(file))
            .Select(file => Path.GetRelativePath(project.Folder, file)).ToList();
        foreach (string file in files)
            if (!project.Pins.Contains(file, StringComparer.OrdinalIgnoreCase)) project.Pins.Add(file);
        SaveProjects();
        HintText.Text = files.Count == 0 ? "Choose text or code files inside the project." : "Project pins saved.";
    }

    private void AttachProjectContext(ProjectWorkspace project)
    {
        int added = 0, skipped = 0;
        foreach (string relative in new[] { "AGENTS.md", "CLAUDE.md" }.Concat(project.Pins).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            string path = Path.GetFullPath(relative, project.Folder);
            if (!ProjectStore.IsInside(project.Folder, path) || !File.Exists(path)) continue;
            if (added >= 8 || new FileInfo(path).Length > 64 * 1024) { skipped++; continue; }
            var file = AttachmentReader.ReadFile(path);
            file.Name = relative;
            if (_pendingFiles.Any(draft => draft.Name == file.Name && draft.Content == file.Content)) continue;
            AttachText(file);
            added++;
        }
        HintText.Text = added > 0 ? $"Added {added} project file(s) to the draft. Review them before sending."
            : "No new project files to attach.";
        if (skipped > 0) HintText.Text += $" {skipped} skipped by the 8-file or 64 KB per-file limit.";
    }

    private void SaveProjects() => ProjectStore.Save(_projects.Where(project => project != _general));
}
