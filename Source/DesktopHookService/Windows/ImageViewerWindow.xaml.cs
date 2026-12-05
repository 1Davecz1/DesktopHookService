using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DesktopHookService.Controls;
using DesktopHookService.Services;

namespace DesktopHookService;

internal partial class ImageViewerWindow : Window
{
    private readonly IReadOnlyList<string> _images;
    private readonly bool _canAttach;
    private BitmapSource? _bitmap;
    private int _index;
    private double _scale = 1;
    private bool _fit = true;
    private Point? _selectStart, _panStart;
    private Point _panOffset;
    private Int32Rect _selection;
    private int _imageRevision;
    public BitmapSource? DraftImage { get; private set; }
    public string? DraftText { get; private set; }
    public string? ReplacedImageName { get; private set; }
    public string? ImageToAttach { get; private set; }

    internal ImageViewerWindow(IReadOnlyList<string> images, int index, bool canAttach)
    {
        _images = images;
        _index = index;
        _canAttach = canAttach;
        InitializeComponent();
        AddToPromptButton.IsEnabled = canAttach;
        Loaded += (_, _) => LoadImage();
    }

    private string NameAt(int index) => _images[index];
    private string CurrentName => NameAt(_index);

    private void AddToPrompt_Click(object sender, RoutedEventArgs e)
    {
        if (!_canAttach) return;
        ImageToAttach = CurrentName;
        DialogResult = true;
    }
    private void LoadImage()
    {
        _imageRevision++;
        _bitmap = null;
        Picture.Source = null;
        _selection = Int32Rect.Empty;
        _selectStart = _panStart = null;
        SelectionLayer.ReleaseMouseCapture();
        Outline.Visibility = OcrPanel.Visibility = Visibility.Collapsed;
        Prev.IsEnabled = _index > 0;
        Next.IsEnabled = _index + 1 < _images.Count;
        CopyButton.IsEnabled = OcrButton.IsEnabled = CropButton.IsEnabled = false;
        SaveButton.IsEnabled = CompareImageButton.IsEnabled = RedactButton.IsEnabled = false;
        CopyButton.Content = "Copy image";
        OcrCopy.Content = "Copy recognized text";
        Info.Text = $"{_index + 1}/{_images.Count}  ·  {CurrentName}";
        Status.Text = "Scroll to zoom · Right-drag to pan · Left-drag to select · Arrow keys to browse";
        try
        {
            var original = Relay.ReadOriginalImage(CurrentName);
            SaveButton.IsEnabled = true;
            Info.Text = $"{_index + 1}/{_images.Count}  ·  {original.FileName}  ·  {original.Bytes.LongLength:N0} bytes";
            _bitmap = Relay.DecodeOriginalImage(CurrentName);
            CompareImageButton.IsEnabled = true;
            Picture.Source = _bitmap;
            Info.Text += $"  ·  {_bitmap.PixelWidth:N0} × {_bitmap.PixelHeight:N0} px";
            _fit = true;
            FitImage();
            CopyButton.IsEnabled = OcrButton.IsEnabled = true;
            Viewport.ScrollToHome();
        }
        catch (Exception e) when (IsImageError(e)) { Status.Text = "Image preview unavailable: " + e.Message; }
    }

    private static bool IsImageError(Exception e) => e is IOException or UnauthorizedAccessException or NotSupportedException or
        FileFormatException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.ExternalException;

    private void FitImage()
    {
        if (_bitmap == null) return;
        double width = Math.Max(1, Viewport.ActualWidth - 24);
        double height = Math.Max(1, Viewport.ActualHeight - 24);
        SetScale(Math.Min(1, Math.Min(width / _bitmap.PixelWidth, height / _bitmap.PixelHeight)));
    }

    private void SetScale(double scale)
    {
        if (_bitmap == null) return;
        _scale = Math.Clamp(scale, 0.001, 12);
        Picture.Width = _bitmap.PixelWidth * _scale;
        Picture.Height = _bitmap.PixelHeight * _scale;
        UpdateOutline();
    }

    private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) { if (_fit) FitImage(); }
    private void Fit_Click(object sender, RoutedEventArgs e) { _fit = true; FitImage(); Viewport.ScrollToHome(); }
    private void Actual_Click(object sender, RoutedEventArgs e) { _fit = false; SetScale(1 / VisualTreeHelper.GetDpi(this).DpiScaleX); }
    private void Viewer_Wheel(object sender, MouseWheelEventArgs e)
    {
        if (_bitmap == null) return;
        _fit = false;
        double before = _scale;
        Point anchor = e.GetPosition(Viewport);
        double x = Viewport.HorizontalOffset, y = Viewport.VerticalOffset;
        SetScale(_scale * (e.Delta > 0 ? 1.18 : 1 / 1.18));
        double ratio = _scale / before;
        Viewport.ScrollToHorizontalOffset((x + anchor.X) * ratio - anchor.X);
        Viewport.ScrollToVerticalOffset((y + anchor.Y) * ratio - anchor.Y);
        e.Handled = true;
    }

    private void Navigate(int delta)
    {
        int next = _index + delta;
        if (next < 0 || next >= _images.Count) return;
        _index = next;
        LoadImage();
    }

    private void Prev_Click(object sender, RoutedEventArgs e) => Navigate(-1);
    private void Next_Click(object sender, RoutedEventArgs e) => Navigate(1);
    private void Viewer_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) { Close(); e.Handled = true; }
        else if (e.OriginalSource is not TextBox && e.Key is Key.Left or Key.Right)
        { Navigate(e.Key == Key.Left ? -1 : 1); e.Handled = true; }
    }

    private void Selection_Down(object sender, MouseButtonEventArgs e)
    {
        if (_bitmap == null || _panStart != null) return;
        _selectStart = e.GetPosition(SelectionLayer);
        _selection = Int32Rect.Empty;
        UpdateOutline();
        SelectionLayer.CaptureMouse();
        e.Handled = true;
    }

    internal static Int32Rect PixelSelection(Point a, Point b, double scale, int width, int height)
    {
        if (Math.Abs(a.X - b.X) < 3 || Math.Abs(a.Y - b.Y) < 3) return Int32Rect.Empty;
        int left = Math.Clamp((int)Math.Floor(Math.Min(a.X, b.X) / scale), 0, width);
        int right = Math.Clamp((int)Math.Ceiling(Math.Max(a.X, b.X) / scale), 0, width);
        int top = Math.Clamp((int)Math.Floor(Math.Min(a.Y, b.Y) / scale), 0, height);
        int bottom = Math.Clamp((int)Math.Ceiling(Math.Max(a.Y, b.Y) / scale), 0, height);
        return right > left && bottom > top ? new Int32Rect(left, top, right - left, bottom - top) : Int32Rect.Empty;
    }

    private void UpdateOutline()
    {
        Outline.Visibility = _selection.IsEmpty ? Visibility.Collapsed : Visibility.Visible;
        if (!_selection.IsEmpty)
        {
            Canvas.SetLeft(Outline, _selection.X * _scale);
            Canvas.SetTop(Outline, _selection.Y * _scale);
            Outline.Width = _selection.Width * _scale;
            Outline.Height = _selection.Height * _scale;
        }
        CropButton.IsEnabled = RedactButton.IsEnabled = _canAttach && !_selection.IsEmpty;
        OcrButton.Content = _selection.IsEmpty ? "Read text" : "Read selected text";
    }

    private void Selection_Move(object sender, MouseEventArgs e)
    {
        if (_panStart is Point pan && e.RightButton == MouseButtonState.Pressed)
        {
            Point now = e.GetPosition(Viewport);
            Viewport.ScrollToHorizontalOffset(_panOffset.X + pan.X - now.X);
            Viewport.ScrollToVerticalOffset(_panOffset.Y + pan.Y - now.Y);
            return;
        }
        if (_bitmap == null || _selectStart is not Point start || e.LeftButton != MouseButtonState.Pressed) return;
        _selection = PixelSelection(start, e.GetPosition(SelectionLayer), _scale, _bitmap.PixelWidth, _bitmap.PixelHeight);
        UpdateOutline();
    }

    private void Selection_Up(object sender, MouseButtonEventArgs e)
    {
        if (_bitmap != null && _selectStart is Point start)
        {
            _selection = PixelSelection(start, e.GetPosition(SelectionLayer), _scale, _bitmap.PixelWidth, _bitmap.PixelHeight);
            UpdateOutline();
        }
        _selectStart = null;
        if (_panStart == null) SelectionLayer.ReleaseMouseCapture();
    }

    private void Pan_Down(object sender, MouseButtonEventArgs e)
    {
        if (_bitmap == null || _selectStart != null) return;
        _panStart = e.GetPosition(Viewport);
        _panOffset = new Point(Viewport.HorizontalOffset, Viewport.VerticalOffset);
        SelectionLayer.CaptureMouse();
        e.Handled = true;
    }

    private void Pan_Up(object sender, MouseButtonEventArgs e)
    {
        _panStart = null;
        if (_selectStart == null) SelectionLayer.ReleaseMouseCapture();
        e.Handled = true;
    }

    private BitmapSource SelectedBitmap() => _selection.IsEmpty ? _bitmap! : new CroppedBitmap(_bitmap!, _selection);
    private void Crop_Click(object sender, RoutedEventArgs e)
    {
        if (_bitmap == null || _selection.IsEmpty || !_canAttach) return;
        DraftImage = SelectedBitmap();
        DialogResult = true;
    }

    private void CompareImage_Click(object sender, RoutedEventArgs e)
    {
        if (_bitmap == null) return;
        try
        {
            var sent = Relay.LoadImage(CurrentName);
            var pair = new System.Windows.Controls.Primitives.UniformGrid { Columns = 2, Margin = new Thickness(14) };
            void Add(string label, BitmapSource bitmap)
            {
                var cell = new DockPanel { Margin = new Thickness(7) };
                var title = new TextBlock { Text = $"{label} · {bitmap.PixelWidth:N0} × {bitmap.PixelHeight:N0} px",
                    Margin = new Thickness(0, 0, 0, 10), FontWeight = FontWeights.SemiBold };
                DockPanel.SetDock(title, Dock.Top);
                cell.Children.Add(title);
                cell.Children.Add(new Image { Source = bitmap, Stretch = Stretch.Uniform });
                pair.Children.Add(cell);
            }
            Add("Original", _bitmap);
            Add("Relay upload", sent);
            new Window { Owner = this, Title = "Original vs. relay upload", Width = 900, Height = 570,
                WindowStartupLocation = WindowStartupLocation.CenterOwner, Background = Background, Foreground = Foreground,
                Content = pair }.ShowDialog();
        }
        catch (Exception ex) when (IsImageError(ex)) { Status.Text = ex.Message; }
    }

    internal static BitmapSource RedactPixels(BitmapSource source, Int32Rect region)
    {
        var bitmap = new WriteableBitmap(new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0));
        int stride = checked(region.Width * 4);
        byte[] black = new byte[checked(stride * region.Height)];
        for (int i = 3; i < black.Length; i += 4) black[i] = 255;
        bitmap.WritePixels(region, black, stride, 0);
        bitmap.Freeze();
        return bitmap;
    }

    private void Redact_Click(object sender, RoutedEventArgs e)
    {
        if (_bitmap == null || _selection.IsEmpty || !_canAttach) return;
        try
        {
            DraftImage = RedactPixels(_bitmap, _selection);
            ReplacedImageName = CurrentName;
            DialogResult = true;
        }
        catch (Exception ex) when (IsImageError(ex)) { Status.Text = ex.Message; }
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        try { Clipboard.SetImage(_bitmap!); CopyButton.Content = "✓ Copied"; }
        catch (Exception ex) when (IsImageError(ex)) { Status.Text = ex.Message; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try { ImageActions.Save(this, CurrentName); }
        catch (Exception ex) when (IsImageError(ex)) { Status.Text = ex.Message; }
    }

    private async void Ocr_Click(object sender, RoutedEventArgs e)
    {
        if (_bitmap == null) return;
        int revision = _imageRevision;
        OcrButton.IsEnabled = false;
        OcrPanel.Visibility = Visibility.Collapsed;
        Status.Text = "Reading text…";
        try
        {
            string text = await ScreenText.ReadAsync(SelectedBitmap());
            if (!IsVisible || revision != _imageRevision) return;
            OcrText.Text = text;
            OcrCopy.Content = "Copy recognized text";
            UseText.IsEnabled = _canAttach;
            OcrPanel.Visibility = string.IsNullOrWhiteSpace(text) ? Visibility.Collapsed : Visibility.Visible;
            Status.Text = string.IsNullOrWhiteSpace(text) ? "No text recognized." : "Review the recognized text before copying or adding it to your draft.";
        }
        catch (Exception ex) when (IsImageError(ex)) { if (IsVisible && revision == _imageRevision) Status.Text = ex.Message; }
        finally { if (revision == _imageRevision) OcrButton.IsEnabled = _bitmap != null; }
    }

    private void OcrCopy_Click(object sender, RoutedEventArgs e) =>
        OcrCopy.Content = ClipboardButton.Copy(OcrText.Text) ? "✓ Copied" : "Copy failed";

    private void UseText_Click(object sender, RoutedEventArgs e)
    {
        if (!_canAttach || string.IsNullOrWhiteSpace(OcrText.Text)) return;
        DraftText = OcrText.Text;
        DialogResult = true;
    }
}
