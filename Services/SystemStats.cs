using System.Runtime.InteropServices;

namespace LiquidNotch.Services;

// CPU via GetSystemTimes (no PerformanceCounter = less memory, faster start), RAM via GlobalMemoryStatusEx
public sealed class SystemStats
{
    public sealed record Snapshot(double Cpu, double RamPct, double UsedGb, double TotalGb);

    ulong _idle0, _kernel0, _user0;
    bool _has;

    public Snapshot Read()
    {
        double cpu = 0;
        if (GetSystemTimes(out var i, out var k, out var u))
        {
            ulong idle = i.Value, kernel = k.Value, user = u.Value;
            if (_has)
            {
                ulong dIdle = idle - _idle0;
                ulong dTotal = (kernel - _kernel0) + (user - _user0);   // kernel time already includes idle time
                if (dTotal > 0) cpu = (1.0 - (double)dIdle / dTotal) * 100.0;
            }
            _idle0 = idle; _kernel0 = kernel; _user0 = user;
            _has = true;
        }

        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref m);
        const double GB = 1073741824.0;
        return new Snapshot(
            Math.Clamp(cpu, 0, 100),
            m.dwMemoryLoad,
            (m.ullTotalPhys - m.ullAvailPhys) / GB,
            m.ullTotalPhys / GB);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FILETIME
    {
        public uint Low, High;
        public readonly ulong Value => ((ulong)High << 32) | Low;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile,
                     ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll")]
    static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);
}