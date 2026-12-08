using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Interop;

namespace LiquidNotch.Services;

// Global hotkeys (they work while any app is in front). Combos look like "Ctrl+Alt+N".
public sealed class Hotkeys : IDisposable
{
    const int WM_HOTKEY = 0x0312;
    const uint MOD_ALT = 0x1, MOD_CONTROL = 0x2, MOD_SHIFT = 0x4, MOD_WIN = 0x8, MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterHotKey(IntPtr hWnd, int id, uint mods, uint vk);

    [DllImport("user32.dll")]
    static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    readonly IntPtr _hwnd;
    readonly HwndSource? _src;
    readonly Dictionary<int, Action> _actions = new();
    int _next = 1;

    public Hotkeys(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _src = HwndSource.FromHwnd(hwnd);
        _src?.AddHook(Hook);
    }

    public bool Register(string combo, Action action, out string? error)
    {
        if (!TryParse(combo, out uint mods, out uint vk, out error)) return false;

        int id = _next++;
        if (!RegisterHotKey(_hwnd, id, mods | MOD_NOREPEAT, vk))
        {
            error = "already used by another app";
            return false;
        }
        _actions[id] = action;
        return true;
    }

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _actions.TryGetValue(wParam.ToInt32(), out var action))
        {
            handled = true;
            try { action(); } catch { }
        }
        return IntPtr.Zero;
    }

    public static bool TryParse(string combo, out uint mods, out uint vk, out string? error)
    {
        mods = 0; vk = 0; error = null;

        var parts = combo.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) { error = "needs a modifier, e.g. Ctrl+Alt+N"; return false; }

        for (int i = 0; i < parts.Length - 1; i++)
        {
            switch (parts[i].ToLowerInvariant())
            {
                case "ctrl": case "control": mods |= MOD_CONTROL; break;
                case "alt": mods |= MOD_ALT; break;
                case "shift": mods |= MOD_SHIFT; break;
                case "win": case "windows": case "super": mods |= MOD_WIN; break;
                default: error = $"unknown modifier '{parts[i]}'"; return false;
            }
        }

        var k = parts[^1];
        if (k.Length == 1 && char.IsDigit(k[0])) k = "D" + k;
        if (k.Equals("esc", StringComparison.OrdinalIgnoreCase)) k = "Escape";
        if (!Enum.TryParse<Key>(k, true, out var key) || key == Key.None)
        {
            error = $"unknown key '{parts[^1]}'";
            return false;
        }

        vk = (uint)KeyInterop.VirtualKeyFromKey(key);
        if (vk == 0) { error = $"unknown key '{parts[^1]}'"; return false; }
        return true;
    }

    public void Dispose()
    {
        foreach (var id in _actions.Keys) UnregisterHotKey(_hwnd, id);
        _actions.Clear();
        _src?.RemoveHook(Hook);
    }
}