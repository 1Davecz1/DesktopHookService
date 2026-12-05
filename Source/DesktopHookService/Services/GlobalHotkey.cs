using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DesktopHookService.Services;

// One system-wide hotkey (works while another app has focus).
public sealed class GlobalHotkey : IDisposable
{
    private const int WmHotkey = 0x0312;
    public const uint Alt = 0x0001, NoRepeat = 0x4000;

    private readonly HwndSource _source;
    private readonly Action _pressed;
    private static int nextId;
    private readonly int hotkeyId;

    public bool Registered { get; }

    public GlobalHotkey(Window window, uint modifiers, uint virtualKey, Action pressed)
    {
        hotkeyId = Interlocked.Increment(ref nextId);
        _pressed = pressed;
        _source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle())!;
        _source.AddHook(Hook);
        Registered = RegisterHotKey(_source.Handle, hotkeyId, modifiers | NoRepeat, virtualKey);
    }

    private IntPtr Hook(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == hotkeyId)
        {
            handled = true;
            _pressed();
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (Registered) UnregisterHotKey(_source.Handle, hotkeyId);
        _source.RemoveHook(Hook);
    }

    [DllImport("user32.dll")] private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] private static extern bool UnregisterHotKey(IntPtr window, int id);
}
