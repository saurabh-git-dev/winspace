using System.Globalization;

namespace WinSpace.Core;

/// <summary>One reading of how busy the PC is. Gpu is null when Windows doesn't report it.</summary>
public readonly record struct UsageSample(double Cpu, ulong MemoryUsed, ulong MemoryTotal, double? Gpu)
{
    public double MemoryPercent => MemoryTotal == 0 ? 0 : 100.0 * MemoryUsed / MemoryTotal;
}

public enum UsageLevel { Normal, Busy, High }

public static class SystemUsage
{
    /// <summary>
    /// CPU busy percent between two GetSystemTimes readings (100-ns ticks). Kernel time includes idle time.
    /// </summary>
    public static double CpuPercent(ulong idle1, ulong kernel1, ulong user1, ulong idle2, ulong kernel2, ulong user2)
    {
        var idle = (double)(idle2 - idle1);
        var total = (double)(kernel2 - kernel1) + (user2 - user1);
        if (total <= 0) return 0;
        return Math.Clamp(100 * (total - idle) / total, 0, 100);
    }

    /// <summary>
    /// GPU busy percent from "GPU Engine" counter instances, as Task Manager shows it: utilisation is summed per
    /// engine type (3D, Copy, VideoDecode…) across processes, and the busiest engine type is the GPU's figure.
    /// Instance names look like "pid_1234_luid_0x0_0x0_phys_0_eng_0_engtype_3D".
    /// </summary>
    public static double? GpuPercent(IEnumerable<(string Instance, double Value)> engines)
    {
        var byType = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
        foreach (var (instance, value) in engines)
        {
            var at = instance.LastIndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
            if (at < 0 || double.IsNaN(value)) continue;
            // Per adapter too: two GPUs are not added together.
            var luid = instance.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
            var phys = instance.IndexOf("_phys", StringComparison.OrdinalIgnoreCase);
            var adapter = luid >= 0 && phys > luid ? instance[luid..phys] : "";
            var key = adapter + "|" + instance[(at + 8)..];
            byType[key] = byType.GetValueOrDefault(key) + value;
        }
        if (byType.Count == 0) return null;
        return Math.Clamp(byType.Values.Max(), 0, 100);
    }

    public static UsageLevel Level(double percent) => percent >= 85 ? UsageLevel.High : percent >= 60 ? UsageLevel.Busy : UsageLevel.Normal;

    /// <summary>"12%" (no decimals; under 1% shows "0%").</summary>
    public static string Percent(double value) => Math.Round(value).ToString("0", CultureInfo.InvariantCulture) + "%";

    /// <summary>"8.1 / 31.9 GB".</summary>
    public static string Memory(ulong used, ulong total) =>
        string.Create(CultureInfo.InvariantCulture, $"{used / 1073741824.0:0.0} / {total / 1073741824.0:0.0} GB");

    /// <summary>"20.9/31.1 GB": compact, for the panel footer.</summary>
    public static string MemoryShort(ulong used, ulong total) =>
        string.Create(CultureInfo.InvariantCulture, $"{used / 1073741824.0:0.0}/{total / 1073741824.0:0.0} GB");

    /// <summary>Tooltip text with all three figures.</summary>
    public static string Describe(UsageSample s) =>
        $"CPU {Percent(s.Cpu)}\nMemory {Percent(s.MemoryPercent)} ({Memory(s.MemoryUsed, s.MemoryTotal)})\nGPU {(s.Gpu is { } g ? Percent(g) : "not reported")}";
}
