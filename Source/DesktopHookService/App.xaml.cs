using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace DesktopHookService;

public partial class App : Application
{
    // Optional: DesktopHookService.exe --snapshot <file.png> [--chat <conversation_id>] [--codex] [--usage] [--help-panel] [--mini]
    // renders the window to a PNG and exits. Handy for sharing what the app looks like.
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    private static void ApplyDarkTitleBar(object sender, RoutedEventArgs e)
    {
        if (sender is not Window window || window.WindowStyle == WindowStyle.None ||
            !OperatingSystem.IsWindowsVersionAtLeast(10, 0, 17763)) return;
        IntPtr handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero) return;
        int enabled = 1;
        if (DwmSetWindowAttribute(handle, 20, ref enabled, sizeof(int)) != 0)
            DwmSetWindowAttribute(handle, 19, ref enabled, sizeof(int));
    }

    protected override void OnStartup(StartupEventArgs e) => Start(e, Services.AccessManager.IsCurrentUserAllowed());

    internal void Start(StartupEventArgs e, bool userAllowed)
    {
        if (!userAllowed)
        {
            EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(ApplyDarkTitleBar));
        base.OnStartup(e);
            MainWindow = new AccessDeniedWindow();
            MainWindow.Show();
            return;
        }

        // A failed file write or a damaged picture shows a message instead of closing the app.
        DispatcherUnhandledException += (_, error) =>
        {
            error.Handled = true;
            MessageBox.Show(error.Exception.Message, "DesktopHookService");
        };
        EventManager.RegisterClassHandler(typeof(Window), FrameworkElement.LoadedEvent, new RoutedEventHandler(ApplyDarkTitleBar));
        base.OnStartup(e);
        var window = new MainWindow();
        MainWindow = window;
        window.Show();

        var args = e.Args.ToList();
        int i = args.IndexOf("--snapshot");
        if (i < 0 || i + 1 >= args.Count) return;

        string file = Path.GetFullPath(args[i + 1]);
        int c = args.IndexOf("--chat");
        string? chatId = c >= 0 && c + 1 < args.Count ? args[c + 1] : null;
        bool codex = args.Contains("--codex");
        bool usage = args.Contains("--usage");
        bool help = args.Contains("--help-panel");
        bool mini = args.Contains("--mini");

        // Runs once the main window has been created and drawn.
        Dispatcher.InvokeAsync(async () =>
        {
            Window target = window.PrepareSnapshot(chatId, codex, usage, help, mini);
            await Task.Delay(3000); // let the status timer read the heartbeat and the layout settle
            SaveWindow(target, file);
            Shutdown();
        }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
    }

    private static void SaveWindow(Window window, string file)
    {
        var content = (FrameworkElement)window.Content;
        var dpi = VisualTreeHelper.GetDpi(content);
        var bitmap = new RenderTargetBitmap(
            (int)(content.ActualWidth * dpi.DpiScaleX), (int)(content.ActualHeight * dpi.DpiScaleY),
            dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
        bitmap.Render(content);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(file);
        encoder.Save(stream);
    }
}
