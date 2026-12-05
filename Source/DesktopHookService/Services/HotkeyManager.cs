using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;

namespace DesktopHookService.Services;

internal sealed class HotkeyManager : IDisposable
{
    private readonly List<GlobalHotkey> registered = new();

    public bool Register(Window owner, string[] shortcuts, Action[] actions)
    {
        Dispose();
        if (new WindowInteropHelper(owner).Handle == IntPtr.Zero || shortcuts.Length != actions.Length) return false;
        bool success = true;
        for (int i = 0; i < shortcuts.Length; i++)
        {
            if (string.IsNullOrWhiteSpace(shortcuts[i])) continue;
            if (!TryParse(shortcuts[i], out uint modifiers, out uint key)) { success = false; continue; }
            var hotkey = new GlobalHotkey(owner, modifiers, key, actions[i]);
            registered.Add(hotkey);
            success &= hotkey.Registered;
        }
        return success;
    }

    public void Dispose()
    {
        foreach (var hotkey in registered) hotkey.Dispose();
        registered.Clear();
    }

    private static bool TryParse(string value, out uint modifiers, out uint key)
    {
        modifiers = key = 0;
        var tokens = value.Split('+', StringSplitOptions.TrimEntries);
        foreach (string token in tokens[..^1])
        {
            uint flag = token.ToUpperInvariant() switch { "ALT" => 1u, "CTRL" => 2u, "SHIFT" => 4u, _ => 0u };
            if (flag == 0 || (modifiers & flag) != 0) return false;
            modifiers |= flag;
        }
        string name = tokens[^1];
        if (name.Equals("Del", StringComparison.OrdinalIgnoreCase)) name = "Delete";
        if (name.Length == 1 && char.IsAsciiDigit(name[0])) name = "D" + name;
        if (!Enum.TryParse(name, true, out Key parsed) || char.IsDigit(name.FirstOrDefault())) return false;
        key = (uint)KeyInterop.VirtualKeyFromKey(parsed);
        return modifiers != 0 && key != 0 && parsed is not (Key.LeftAlt or Key.RightAlt or Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.System);
    }
}
