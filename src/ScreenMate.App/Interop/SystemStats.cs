using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>系统状态快照（不引入 PerformanceCounter / WMI 依赖，直接走 Win32）。</summary>
public static class SystemStats
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME idle, out FILETIME kernel, out FILETIME user);

    private static long _lastIdle;
    private static long _lastKernel;
    private static long _lastUser;

    /// <summary>采样 CPU / 内存快照。</summary>
    public static (double CpuPercent, ulong TotalMemoryBytes, ulong AvailableMemoryBytes) Sample()
    {
        var cpu = 0d;
        if (GetSystemTimes(out var idle, out var kernel, out var user))
        {
            var idleTicks = ToLong(idle);
            var kernelTicks = ToLong(kernel);
            var userTicks = ToLong(user);

            var totalDelta = (kernelTicks - _lastKernel) + (userTicks - _lastUser);
            var idleDelta = idleTicks - _lastIdle;
            if (_lastKernel != 0 && totalDelta > 0)
            {
                cpu = Math.Clamp(100d * (totalDelta - idleDelta) / totalDelta, 0, 100);
            }

            _lastIdle = idleTicks;
            _lastKernel = kernelTicks;
            _lastUser = userTicks;
        }

        var status = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref status);

        return (Math.Round(cpu, 1), status.ullTotalPhys, status.ullAvailPhys);
    }

    private static long ToLong(FILETIME ft) => ((long)ft.dwHighDateTime << 32) + ft.dwLowDateTime;
}
