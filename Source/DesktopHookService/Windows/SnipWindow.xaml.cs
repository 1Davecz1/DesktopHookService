using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using DesktopHookService.Services;

namespace DesktopHookService;

// One overlay across the whole virtual screen (all monitors), over a frozen picture of it.
public partial class SnipWindow : Window
{
    private readonly BitmapSource _screen;
    private readonly Int32Rect _area;   // physical pixels; X/Y are negative for monitors left of / above the main one
    private Point _start;
    private bool _dragging;

    public BitmapSource? Cropped { get; private set; }

    private SnipWindow(Int32Rect area, BitmapSource screen)
    {
        InitializeComponent();
        _area = area;
        _screen = screen;
        Frozen.Source = screen;
        SourceInitialized += (_, _) => Cover();
        // again: a monitor with another scale would otherwise resize the window
        Loaded += (_, _) => { Cover(); Activate(); PlaceHint(); };
        DpiChanged += (_, _) => Dispatcher.InvokeAsync(() => { Cover(); PlaceHint(); });
        SizeChanged += (_, _) => PlaceHint();
    }

    // Shows the overlay and returns the selected picture, or null if the user cancelled.
    public static Task<BitmapSource?> SelectAsync()
    {
        var virtualScreen = System.Windows.Forms.SystemInformation.VirtualScreen;
        var area = new Int32Rect(virtualScreen.X, virtualScreen.Y, virtualScreen.Width, virtualScreen.Height);
        var window = new SnipWindow(area, ScreenText.Capture(area));
        var result = new TaskCompletionSource<BitmapSource?>();
        window.Closed += (_, _) => result.TrySetResult(window.Cropped);
        window.Show();
        return result.Task;
    }

    // Keeps the instructions on the main monitor, not in a gap between monitors.
    private void PlaceHint()
    {
        var main = System.Windows.Forms.Screen.PrimaryScreen?.Bounds;
        if (main is not { } m || ActualWidth <= 0 || _area.Width <= 0) return;
        double scaleX = ActualWidth / _area.Width, scaleY = ActualHeight / _area.Height;
        Hint.Margin = new Thickness((m.X - _area.X) * scaleX, (m.Y - _area.Y) * scaleY + 24, 0, 0);
        Hint.Width = m.Width * scaleX;
    }

    // Window positions are given in physical pixels, which is what the monitor list uses.
    private void Cover() =>
        SetWindowPos(new WindowInteropHelper(this).Handle, new IntPtr(-1) /* topmost */,
            _area.X, _area.Y, _area.Width, _area.Height, 0x0010 /* no activate */);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) Close();
    }

    private void Surface_Down(object sender, MouseButtonEventArgs e)
    {
        _start = e.GetPosition(Surface);
        _dragging = true;
        Surface.CaptureMouse();
        Selection.Visibility = Visibility.Visible;
        Draw(_start);
    }

    private void Surface_Move(object sender, MouseEventArgs e)
    {
        if (_dragging) Draw(e.GetPosition(Surface));
    }

    private void Surface_Up(object sender, MouseButtonEventArgs e)
    {
        if (!_dragging) return;
        _dragging = false;
        Surface.ReleaseMouseCapture();
        var rect = new Rect(_start, e.GetPosition(Surface));
        rect.Intersect(new Rect(0, 0, Surface.ActualWidth, Surface.ActualHeight));

        // Window units -> picture pixels (they differ when Windows display scaling isn't 100 %).
        double sx = _screen.PixelWidth / Surface.ActualWidth, sy = _screen.PixelHeight / Surface.ActualHeight;
        int x = (int)(rect.X * sx), y = (int)(rect.Y * sy);
        int w = Math.Min((int)(rect.Width * sx), _screen.PixelWidth - x);
        int h = Math.Min((int)(rect.Height * sy), _screen.PixelHeight - y);
        if (w > 5 && h > 5) Cropped = new CroppedBitmap(_screen, new Int32Rect(x, y, w, h));
        Close();
    }

    private void Draw(Point now)
    {
        var rect = new Rect(_start, now);
        Canvas.SetLeft(Selection, rect.X);
        Canvas.SetTop(Selection, rect.Y);
        Selection.Width = rect.Width;
        Selection.Height = rect.Height;
    }
}
