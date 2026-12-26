using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using WinSpace.Core;

namespace WinSpace;

/// <summary>
/// Reads CPU, memory and GPU use. CPU from GetSystemTimes, memory from GlobalMemoryStatusEx, GPU from the
/// "GPU Engine" performance counters (what Task Manager uses). Not thread-safe: call Sample from one thread.
/// </summary>
internal sealed class SystemMonitor : IDisposable
{
    private ulong _idle, _kernel, _user;
    private bool _haveTimes;
    private IntPtr _query, _gpuCounter;
    private bool _gpuReady;

    public SystemMonitor()
    {
        _haveTimes = ReadTimes(out _idle, out _kernel, out _user);
        try
        {
            if (PdhOpenQuery(null, IntPtr.Zero, out _query) == 0 &&
                PdhAddEnglishCounter(_query, @"\GPU Engine(*)\Utilization Percentage", IntPtr.Zero, out _gpuCounter) == 0)
            {
                PdhCollectQueryData(_query); // rates need two collections
                _gpuReady = true;
            }
        }
        catch (Exception ex)
        {
            Log.Error(ex);
        }
    }

    public UsageSample Sample()
    {
        double cpu = 0;
        if (ReadTimes(out var idle, out var kernel, out var user))
        {
            if (_haveTimes) cpu = SystemUsage.CpuPercent(_idle, _kernel, _user, idle, kernel, user);
            (_idle, _kernel, _user, _haveTimes) = (idle, kernel, user, true);
        }

        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        GlobalMemoryStatusEx(ref mem);
        return new UsageSample(cpu, mem.ullTotalPhys - mem.ullAvailPhys, mem.ullTotalPhys, ReadGpu());
    }

    private double? ReadGpu()
    {
        if (!_gpuReady) return null;
        try
        {
            if (PdhCollectQueryData(_query) != 0) return null;
            uint size = 0, count = 0;
            var status = PdhGetFormattedCounterArrayW(_gpuCounter, PDH_FMT_DOUBLE, ref size, ref count, IntPtr.Zero);
            if (status != PDH_MORE_DATA || size == 0) return null;
            var buffer = Marshal.AllocHGlobal((int)size);
            try
            {
                if (PdhGetFormattedCounterArrayW(_gpuCounter, PDH_FMT_DOUBLE, ref size, ref count, buffer) != 0) return null;
                var engines = new List<(string, double)>((int)count);
                var itemSize = Marshal.SizeOf<PDH_FMT_COUNTERVALUE_ITEM_DOUBLE>();
                for (var i = 0; i < count; i++)
                {
                    var item = Marshal.PtrToStructure<PDH_FMT_COUNTERVALUE_ITEM_DOUBLE>(buffer + i * itemSize);
                    if (item.CStatus != 0) continue;
                    engines.Add((Marshal.PtrToStringUni(item.szName) ?? "", item.doubleValue));
                }
                return SystemUsage.GpuPercent(engines);
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static bool ReadTimes(out ulong idle, out ulong kernel, out ulong user)
    {
        var ok = GetSystemTimes(out var i, out var k, out var u);
        (idle, kernel, user) = (i, k, u);
        return ok;
    }

    public void Dispose()
    {
        if (_query != IntPtr.Zero) PdhCloseQuery(_query);
        _query = IntPtr.Zero;
        _gpuReady = false;
    }

    // ---------------------------------------------------------------- native

    private const uint PDH_FMT_DOUBLE = 0x00000200;
    private const int PDH_MORE_DATA = unchecked((int)0x800007D2);

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength, dwMemoryLoad;
        public ulong ullTotalPhys, ullAvailPhys, ullTotalPageFile, ullAvailPageFile, ullTotalVirtual, ullAvailVirtual, ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PDH_FMT_COUNTERVALUE_ITEM_DOUBLE
    {
        public IntPtr szName;
        public uint CStatus;
        public double doubleValue; // the union's double, 8-aligned after CStatus
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out ulong idle, out ulong kernel, out ulong user);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX buffer);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhOpenQuery(string? dataSource, IntPtr userData, out IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhAddEnglishCounter(IntPtr query, string path, IntPtr userData, out IntPtr counter);

    [DllImport("pdh.dll")]
    private static extern int PdhCollectQueryData(IntPtr query);

    [DllImport("pdh.dll", CharSet = CharSet.Unicode)]
    private static extern int PdhGetFormattedCounterArrayW(IntPtr counter, uint format, ref uint bufferSize, ref uint itemCount, IntPtr items);

    [DllImport("pdh.dll")]
    private static extern int PdhCloseQuery(IntPtr query);
}
