using System.Runtime.InteropServices;
using System.Text;

namespace LiquidNotch.Services;

// Fallback key capture used only when Windows refuses to give the quick-add pill keyboard focus.
// While active, typed keys are delivered here and swallowed so the foreground app does not see them.
// Key-ups, modifier keys, and non-paste shortcuts always pass through to Windows.
public sealed class KeyCapture : IDisposable
{
    const int WH_KEYBOARD_LL = 13, WH_MOUSE_LL = 14;
    const int WM_KEYDOWN = 0x100, WM_SYSKEYDOWN = 0x104;
    const int WM_LBUTTONDOWN = 0x201, WM_RBUTTONDOWN = 0x204, WM_MBUTTONDOWN = 0x207;

    delegate IntPtr HookProc(int code, IntPtr w, IntPtr l);

    [StructLayout(LayoutKind.Sequential)]
    struct KBDLLHOOKSTRUCT { public uint vkCode, scanCode, flags, time; public IntPtr extra; }

    [StructLayout(LayoutKind.Sequential)]
    struct MSLLHOOKSTRUCT { public int x, y; public uint mouseData, flags, time; public IntPtr extra; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SetWindowsHookEx(int idHook, HookProc fn, IntPtr hMod, uint threadId);

    [DllImport("user32.dll")] static extern bool UnhookWindowsHookEx(IntPtr hhk);
    [DllImport("user32.dll")] static extern IntPtr CallNextHookEx(IntPtr hhk, int code, IntPtr w, IntPtr l);

    [DllImport("user32.dll")]
    static extern int ToUnicodeEx(uint vk, uint scan, byte[] state,
        [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder buf, int cch, uint flags, IntPtr hkl);

    [DllImport("user32.dll")] static extern short GetKeyState(int vk);
    [DllImport("user32.dll")] static extern IntPtr GetKeyboardLayout(uint thread);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern IntPtr GetModuleHandle(string? name);

    public event Action<uint, string?, bool>? Key;     // virtual key, typed text (or null), ctrl held
    public event Action<int, int>? Click;              // screen position of a mouse button press

    // Stored in fields so the GC cannot collect the delegates while hooks are installed
    HookProc? _kbProc, _msProc;
    IntPtr _kb, _ms;
    bool _shift, _ctrl, _alt, _caps;

    public bool Start()
    {
        if (_kb != IntPtr.Zero) return true;

        _caps = (GetKeyState(0x14) & 1) != 0;
        _shift = (GetKeyState(0x10) & 0x8000) != 0;
        _ctrl = (GetKeyState(0x11) & 0x8000) != 0;
        _alt = (GetKeyState(0x12) & 0x8000) != 0;

        _kbProc = KeyHook;
        _msProc = MouseHook;
        var mod = GetModuleHandle(null);
        _kb = SetWindowsHookEx(WH_KEYBOARD_LL, _kbProc, mod, 0);
        if (_kb == IntPtr.Zero) return false;
        _ms = SetWindowsHookEx(WH_MOUSE_LL, _msProc, mod, 0);
        return true;
    }

    IntPtr KeyHook(int code, IntPtr w, IntPtr l)
    {
        if (code < 0) return CallNextHookEx(_kb, code, w, l);

        int msg = w.ToInt32();
        var k = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(l);
        bool down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
        uint vk = k.vkCode;

        // Track modifiers and always pass them through so Windows never sees a stuck modifier
        if (vk is 0xA0 or 0xA1 or 0x10) { _shift = down; return CallNextHookEx(_kb, code, w, l); }
        if (vk is 0xA2 or 0xA3 or 0x11) { _ctrl = down; return CallNextHookEx(_kb, code, w, l); }
        if (vk is 0xA4 or 0xA5 or 0x12) { _alt = down; return CallNextHookEx(_kb, code, w, l); }
        if (vk is 0x5B or 0x5C) return CallNextHookEx(_kb, code, w, l);      // Windows keys

        if (!down) return CallNextHookEx(_kb, code, w, l);                    // Key-ups always pass through
        if (vk == 0x14) { _caps = !_caps; return CallNextHookEx(_kb, code, w, l); } // CapsLock still works

        // Let Alt shortcuts and Ctrl shortcuts (except Ctrl+V) pass through to Windows
        if (_alt && !_ctrl) return CallNextHookEx(_kb, code, w, l);
        if (_ctrl && !_alt && vk != 0x56) return CallNextHookEx(_kb, code, w, l);

        string? text = ToText(vk, k.scanCode);
        if (text is { Length: 1 } && char.IsControl(text[0])) text = null;
        try { Key?.Invoke(vk, text, _ctrl); } catch { }
        return (IntPtr)1;                                                      // Swallow key press
    }

    IntPtr MouseHook(int code, IntPtr w, IntPtr l)
    {
        if (code >= 0)
        {
            int msg = w.ToInt32();
            if (msg is WM_LBUTTONDOWN or WM_RBUTTONDOWN or WM_MBUTTONDOWN)
            {
                var m = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(l);
                try { Click?.Invoke(m.x, m.y); } catch { }
            }
        }
        return CallNextHookEx(_ms, code, w, l);
    }

    string? ToText(uint vk, uint scan)
    {
        var state = new byte[256];
        if (_shift) state[0x10] = 0x80;
        if (_caps) state[0x14] = 0x01;
        if (_ctrl && _alt) { state[0x11] = 0x80; state[0x12] = 0x80; }         // AltGr

        var fg = GetForegroundWindow();
        uint thread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        var sb = new StringBuilder(8);
        int n = ToUnicodeEx(vk, scan, state, sb, sb.Capacity, 4, GetKeyboardLayout(thread));
        return n > 0 ? sb.ToString(0, n) : null;
    }

    public void Dispose()
    {
        if (_kb != IntPtr.Zero) UnhookWindowsHookEx(_kb);
        if (_ms != IntPtr.Zero) UnhookWindowsHookEx(_ms);
        _kb = _ms = IntPtr.Zero;
        _kbProc = _msProc = null;
    }
}
