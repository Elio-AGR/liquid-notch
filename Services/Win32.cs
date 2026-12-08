using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace LiquidNotch.Services;

static class Win32
{
    // Fullscreen detection: flip these if you get false positives / negatives
    public static bool UseShellState = true;   // Windows' own "fullscreen app running" check
    public static bool UseGeometry = true;     // foreground window covers the whole monitor, no title bar

    // Windows from these processes are never treated as a "fullscreen app" (live wallpaper engines etc.).
    // Prefix match, case-insensitive. Add yours if you use another wallpaper tool.
    public static string[] IgnoreProcesses =
    {
        "Lively", "wallpaper", "webwallpaper",                              // live wallpapers
        "explorer", "StartMenuExperienceHost", "SearchHost", "SearchApp",   // desktop, Start, Search
        "ShellExperienceHost", "ShellHost", "TextInputHost"                 // notification center, quick settings, tray flyouts
    };

    // Why the last "fullscreen" decision was made (written to fullscreen.log)
    public static string LastReason = "";

    const int GWL_EXSTYLE = -20, GWL_STYLE = -16;
    const int WS_EX_TOOLWINDOW = 0x00000080;
    const int WS_EX_NOACTIVATE = 0x08000000;
    const int WS_CAPTION = 0x00C00000;
    const uint SWP_NOSIZE = 0x0001, SWP_NOMOVE = 0x0002, SWP_NOACTIVATE = 0x0010;
    const int SW_HIDE = 0, SW_SHOWNOACTIVATE = 4;
    const uint MONITOR_DEFAULTTONEAREST = 2;
    const uint GA_PARENT = 1;
    static readonly IntPtr HWND_TOPMOST = new(-1);

    [StructLayout(LayoutKind.Sequential)]
    struct RECT { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    struct MONITORINFO { public int cbSize; public RECT rcMonitor; public RECT rcWork; public uint dwFlags; }

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hWnd, int nIndex);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int cmd);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern IntPtr GetDesktopWindow();
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hWnd, out RECT r);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hWnd, uint flags);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr hMon, ref MONITORINFO mi);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hWnd, StringBuilder sb, int max);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);

    static IntPtr Handle(Window w) => new WindowInteropHelper(w).Handle;

    // Hide from Alt+Tab / Task View and never steal focus
    public static void HideFromSwitcher(Window w)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        SetWindowLong(h, GWL_EXSTYLE, GetWindowLong(h, GWL_EXSTYLE) | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE);
    }

    // Move to the top of the topmost band (in front of YASB), without activating
    public static void KeepOnTop(Window w)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        SetWindowPos(h, HWND_TOPMOST, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
    }

    public static void SetVisible(Window w, bool visible)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        ShowWindow(h, visible ? SW_SHOWNOACTIVATE : SW_HIDE);
    }

    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll")] static extern bool SetProcessWorkingSetSize(IntPtr hProcess, IntPtr min, IntPtr max);

    // Shrinks the memory shown in Task Manager: compacts the managed heap and trims unused pages
    public static void TrimMemory()
    {
        try
        {
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
            SetProcessWorkingSetSize(GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
        }
        catch { }
    }

    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);

    public static IntPtr Foreground() => GetForegroundWindow();

    public static void RestoreForeground(IntPtr h)
    {
        if (h != IntPtr.Zero) SetForegroundWindow(h);
    }

    // true = the window may take keyboard focus (while you type); false = it never steals focus again
    public static void SetActivatable(Window w, bool on)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        int ex = GetWindowLong(h, GWL_EXSTYLE);
        ex = on ? ex & ~WS_EX_NOACTIVATE : ex | WS_EX_NOACTIVATE;
        SetWindowLong(h, GWL_EXSTYLE, ex);
    }

    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool fAttach);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();

    // Takes the keyboard focus even while another app is in front (Windows is picky about that)
    public static void ForceForeground(IntPtr h)
    {
        if (h == IntPtr.Zero) return;
        var fg = GetForegroundWindow();
        uint fgThread = fg == IntPtr.Zero ? 0 : GetWindowThreadProcessId(fg, out _);
        uint me = GetCurrentThreadId();
        bool attached = fgThread != 0 && fgThread != me && AttachThreadInput(me, fgThread, true);
        SetForegroundWindow(h);
        if (attached) AttachThreadInput(me, fgThread, false);
    }

    // ---------- helpers ----------
    static uint _cachePid;
    static string _cacheName = "";

    static string ProcessName(uint pid)
    {
        if (pid == _cachePid) return _cacheName;
        string name = "";
        try { using var p = Process.GetProcessById((int)pid); name = p.ProcessName; } catch { }
        _cachePid = pid;
        _cacheName = name;
        return name;
    }

    static string ClassOf(IntPtr h)
    {
        var sb = new StringBuilder(128);
        GetClassName(h, sb, sb.Capacity);
        return sb.ToString();
    }

    static bool IsDesktopClass(string c) =>
        c is "Progman" or "WorkerW" or "Shell_TrayWnd" or "Shell_SecondaryTrayWnd";

    static string Describe(IntPtr h)
    {
        GetWindowThreadProcessId(h, out uint pid);
        return $"{ClassOf(h)} / {ProcessName(pid)}";
    }

    // Our own window, the desktop itself, and wallpaper-engine windows never count as "fullscreen apps"
    static bool IsIgnorable(IntPtr fg)
    {
        GetWindowThreadProcessId(fg, out uint pid);
        if (pid == (uint)Environment.ProcessId) return true;

        if (IsDesktopClass(ClassOf(fg))) return true;

        // wallpaper engines embed their window into the desktop (child of Progman/WorkerW)
        var parent = GetAncestor(fg, GA_PARENT);
        for (int i = 0; i < 6 && parent != IntPtr.Zero && parent != GetDesktopWindow(); i++)
        {
            if (IsDesktopClass(ClassOf(parent))) return true;
            parent = GetAncestor(parent, GA_PARENT);
        }

        var name = ProcessName(pid);
        foreach (var prefix in IgnoreProcesses)
            if (name.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;

        return false;
    }

    public static bool IsFullscreenActive()
    {
        try
        {
            var fg = GetForegroundWindow();
            if (fg == IntPtr.Zero) return false;
            if (IsIgnorable(fg)) return false;

            if (UseShellState &&
                SHQueryUserNotificationState(out int st) == 0 &&
                (st == 2 || st == 3 || st == 4))   // busy / D3D fullscreen / presentation mode
            {
                LastReason = $"shell state {st}: {Describe(fg)}";
                return true;
            }

            if (!UseGeometry) return false;

            if (!GetWindowRect(fg, out var r)) return false;
            var mon = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            var mi = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(mon, ref mi)) return false;

            bool covers = r.Left <= mi.rcMonitor.Left && r.Top <= mi.rcMonitor.Top &&
                          r.Right >= mi.rcMonitor.Right && r.Bottom >= mi.rcMonitor.Bottom;
            if (!covers) return false;

            // a normal maximized window keeps its title bar; fullscreen video/games don't
            int style = GetWindowLong(fg, GWL_STYLE);
            if ((style & WS_CAPTION) == WS_CAPTION) return false;

            LastReason = $"geometry: {Describe(fg)}";
            return true;
        }
        catch { return false; }
    }
}