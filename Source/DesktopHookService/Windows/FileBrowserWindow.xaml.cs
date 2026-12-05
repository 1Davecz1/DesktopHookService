using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using DesktopHookService.Services;
using Microsoft.VisualBasic.FileIO;

namespace DesktopHookService;

public partial class FileBrowserWindow : Window
{
    private readonly string root;
    private string folder;
    private string? opened;
    private string original = "";
    private bool dirty => Document.Text != original;
    private sealed record Entry(string Path, bool IsFolder)
    {
        public string Label => (IsFolder ? "›  " : "    ") + System.IO.Path.GetFileName(Path);
    }

    public FileBrowserWindow(string? projectFolder = null)
    {
        InitializeComponent();
        root = projectFolder ?? AppPaths.Root;
        folder = root;
        Closing += (_, args) => args.Cancel = !CanDiscard();
        Refresh();
    }

    private bool CanDiscard() => !dirty ||
        MessageBox.Show(this, "Discard unsaved file edits?", "DesktopHookService Files", MessageBoxButton.YesNo) == MessageBoxResult.Yes;

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or
            NotSupportedException or OperationCanceledException or System.Security.SecurityException)
        { Feedback.Text = error.Message; }
    }

    private void Refresh() => Run(() =>
    {
        Location.Text = folder;
        Entries.ItemsSource = new DirectoryInfo(folder).EnumerateFileSystemInfos()
            .Where(item => !item.Attributes.HasFlag(FileAttributes.ReparsePoint))
            .Select(item => new Entry(item.FullName, item.Attributes.HasFlag(FileAttributes.Directory)))
            .OrderByDescending(item => item.IsFolder).ThenBy(item => item.Label).ToArray();
    });

    private static void CheckEntry(string path)
    {
        if (File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint))
            throw new IOException("Links and mount points are unavailable in this browser.");
    }

    private void ResetEditor()
    {
        opened = null;
        original = Document.Text = "";
        SaveButton.IsEnabled = Document.IsEnabled = false;
    }

    private void Navigate(string path)
    {
        if (!CanDiscard()) return;
        CheckEntry(path);
        ResetEditor();
        folder = path;
        Refresh();
    }

    private void UpClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (!Path.TrimEndingDirectorySeparator(folder).Equals(Path.TrimEndingDirectorySeparator(root), StringComparison.OrdinalIgnoreCase) &&
            Directory.GetParent(folder) is { } parent) Navigate(parent.FullName);
    });

    private void RefreshClick(object sender, RoutedEventArgs e) => Refresh();

    private void OpenClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (Entries.SelectedItem is not Entry item) return;
        if (item.IsFolder) { Navigate(item.Path); return; }
        if (!CanDiscard()) return;
        CheckEntry(item.Path);
        if (new FileInfo(item.Path).Length > 2 * 1024 * 1024)
            throw new IOException("Use a dedicated editor for files larger than 2 MB.");
        string text = File.ReadAllText(item.Path, new UTF8Encoding(false, true));
        if (text.Contains('\0')) throw new IOException("This file does not appear to contain plain text.");
        opened = item.Path;
        original = text;
        Document.Text = text;
        Document.IsEnabled = true;
        SaveButton.IsEnabled = false;
        Feedback.Text = "Editing " + opened;
    });

    private void SaveClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (opened == null) return;
        CheckEntry(opened);
        if (File.ReadAllText(opened, new UTF8Encoding(false, true)) != original)
            throw new IOException("The file changed on disk. Reopen it before saving.");
        string temp = Path.Combine(folder, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            File.WriteAllText(temp, Document.Text);
            File.Move(temp, opened, true);
        }
        finally { if (File.Exists(temp)) File.Delete(temp); }
        original = Document.Text;
        SaveButton.IsEnabled = false;
        Feedback.Text = "Saved " + opened;
        Refresh();
    });

    private void DocumentChanged(object sender, TextChangedEventArgs e)
    {
        if (opened != null) SaveButton.IsEnabled = dirty;
    }

    private string? ChooseName(string title, string initial)
    {
        var dialog = new RenameWindow(initial) { Owner = this, Title = title };
        if (dialog.ShowDialog() != true) return null;
        string name = dialog.NewTitle;
        if (!FileInjector.IsValidFileName(name) || name is "." or ".." || name.EndsWith('.') || name.EndsWith(' '))
            throw new IOException("Enter a single valid Windows file or folder name.");
        return Path.Combine(folder, name);
    }

    private void NewFileClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (ChooseName("New file", "untitled.txt") is not { } path) return;
        using (File.Open(path, FileMode.CreateNew)) { }
        Feedback.Text = "Created " + path;
        Refresh();
    });

    private void NewFolderClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (ChooseName("New folder", "New folder") is not { } path) return;
        Directory.CreateDirectory(path);
        Feedback.Text = "Folder ready: " + path;
        Refresh();
    });

    private void RenameClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (Entries.SelectedItem is not Entry item || (opened == item.Path && !CanDiscard())) return;
        if (ChooseName("Rename", Path.GetFileName(item.Path)) is not { } path || path == item.Path) return;
        CheckEntry(item.Path);
        if (item.IsFolder) Directory.Move(item.Path, path); else File.Move(item.Path, path);
        if (opened == item.Path) ResetEditor();
        Feedback.Text = "Renamed to " + path;
        Refresh();
    });

    private void DeleteClick(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (Entries.SelectedItem is not Entry item || (opened == item.Path && !CanDiscard())) return;
        CheckEntry(item.Path);
        bool recycle = new DriveInfo(Path.GetPathRoot(item.Path)!).DriveType == DriveType.Fixed;
        string question = recycle ? "Move this item to the Recycle Bin?" : "Permanently delete this item? Network folders must be empty.";
        if (MessageBox.Show(this, question + "\n" + item.Path, "Confirm deletion", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        if (recycle)
        {
            if (item.IsFolder) FileSystem.DeleteDirectory(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
            else FileSystem.DeleteFile(item.Path, UIOption.OnlyErrorDialogs, RecycleOption.SendToRecycleBin, UICancelOption.ThrowException);
        }
        else if (item.IsFolder) Directory.Delete(item.Path);
        else File.Delete(item.Path);
        if (opened == item.Path) ResetEditor();
        Feedback.Text = (recycle ? "Moved to Recycle Bin: " : "Deleted: ") + item.Path;
        Refresh();
    });
}
