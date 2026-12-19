using System.Runtime.InteropServices;

namespace HwMonitor;

/// <summary>
/// Physical RAM used/total, read from the OS via GlobalMemoryStatusEx — the same
/// source Task Manager's "In use" figure comes from. Generation-agnostic: identical
/// on DDR4 and DDR5 systems, and independent of any sensor/driver support.
/// </summary>
internal static class SysMemory
{
    [StructLayout(LayoutKind.Sequential)]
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

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    /// <summary>Used and total physical memory in GB. Returns false on failure,
    /// leaving both outputs at 0 so callers can show an em-dash instead.</summary>
    public static bool TryGet(out double usedGb, out double totalGb)
    {
        usedGb = totalGb = 0;
        var m = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref m) || m.ullTotalPhys == 0) return false;
        totalGb = m.ullTotalPhys / 1073741824.0;
        usedGb = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
        return true;
    }
}