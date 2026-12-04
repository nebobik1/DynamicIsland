using System.IO;
using System.Runtime.InteropServices;

namespace DynamicIsland.Services;

public sealed record SystemStats(
    double CpuPercent,
    double RamPercent,
    double RamUsedGb,
    double RamTotalGb,
    double DiskUsedPercent,
    double DiskFreeGb,
    double DiskTotalGb,
    string PowerText);

public sealed class SystemMonitorService
{
    private ulong _prevIdle;
    private ulong _prevKernel;
    private ulong _prevUser;
    private bool _hasBaseline;

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
        public ulong ToUInt64() => ((ulong)dwHighDateTime << 32) | dwLowDateTime;
    }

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
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FILETIME idleTime, out FILETIME kernelTime, out FILETIME userTime);

    [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    public SystemStats Sample()
    {
        double cpu = SampleCpu();

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        double ramPercent = 0, ramUsedGb = 0, ramTotalGb = 0;
        const double gb = 1024.0 * 1024.0 * 1024.0;

        if (GlobalMemoryStatusEx(ref mem))
        {
            ramTotalGb = mem.ullTotalPhys / gb;
            ramUsedGb = (mem.ullTotalPhys - mem.ullAvailPhys) / gb;
            ramPercent = mem.dwMemoryLoad;
        }

        double diskUsedPct = 0, diskFreeGb = 0, diskTotalGb = 0;
        try
        {
            string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(sysRoot);
            if (drive.IsReady && drive.TotalSize > 0)
            {
                diskTotalGb = drive.TotalSize / gb;
                diskFreeGb = drive.AvailableFreeSpace / gb;
                diskUsedPct = (1.0 - (double)drive.AvailableFreeSpace / drive.TotalSize) * 100.0;
            }
        }
        catch { }

        string powerText = "Сеть";
        if (GetSystemPowerStatus(out var pwr))
        {
            if (pwr.BatteryFlag == 128) // No system battery (desktop PC)
                powerText = "ПК · от сети";
            else if (pwr.BatteryLifePercent <= 100)
                powerText = pwr.ACLineStatus == 1 ? $"Заряд {pwr.BatteryLifePercent}%" : $"Батарея {pwr.BatteryLifePercent}%";
        }

        return new SystemStats(cpu, ramPercent, ramUsedGb, ramTotalGb, diskUsedPct, diskFreeGb, diskTotalGb, powerText);
    }

    private double SampleCpu()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
            return 0;

        ulong idle = idleFt.ToUInt64();
        ulong kernel = kernelFt.ToUInt64();
        ulong user = userFt.ToUInt64();

        if (!_hasBaseline)
        {
            _prevIdle = idle;
            _prevKernel = kernel;
            _prevUser = user;
            _hasBaseline = true;
            return 0;
        }

        ulong idleDiff = idle - _prevIdle;
        ulong kernelDiff = kernel - _prevKernel;
        ulong userDiff = user - _prevUser;

        _prevIdle = idle;
        _prevKernel = kernel;
        _prevUser = user;

        ulong total = kernelDiff + userDiff;
        if (total == 0) return 0;

        double usage = (double)(total - idleDiff) / total * 100.0;
        return Math.Clamp(usage, 0.0, 100.0);
    }
}
