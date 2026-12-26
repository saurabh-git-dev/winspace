using WinSpace.Core;
using Xunit;

namespace WinSpace.Tests;

public class SystemUsageTests
{
    [Fact]
    public void Cpu_is_the_share_of_time_not_idle()
    {
        // kernel includes idle: 1000 kernel (of which 600 idle) + 1000 user = 2000 total, 600 idle -> 70%
        Assert.Equal(70, SystemUsage.CpuPercent(0, 0, 0, 600, 1000, 1000), 3);
        Assert.Equal(0, SystemUsage.CpuPercent(5, 5, 5, 5, 5, 5)); // no time passed
        Assert.Equal(0, SystemUsage.CpuPercent(0, 0, 0, 1000, 1000, 0)); // all idle
    }

    [Fact]
    public void Gpu_sums_each_engine_type_and_takes_the_busiest()
    {
        var engines = new[]
        {
            ("pid_100_luid_0x0_0xD1_phys_0_eng_0_engtype_3D", 20.0),
            ("pid_200_luid_0x0_0xD1_phys_0_eng_0_engtype_3D", 15.0),
            ("pid_300_luid_0x0_0xD1_phys_0_eng_5_engtype_VideoDecode", 30.0),
            ("pid_300_luid_0x0_0xD1_phys_0_eng_2_engtype_Copy", 1.0),
        };
        Assert.Equal(35, SystemUsage.GpuPercent(engines));
    }

    [Fact]
    public void Two_gpus_are_not_added_together()
    {
        var engines = new[]
        {
            ("pid_1_luid_0x0_0xAA_phys_0_eng_0_engtype_3D", 40.0),
            ("pid_2_luid_0x0_0xBB_phys_0_eng_0_engtype_3D", 50.0),
        };
        Assert.Equal(50, SystemUsage.GpuPercent(engines));
    }

    [Fact]
    public void Gpu_is_unknown_without_engine_counters_and_capped_at_100()
    {
        Assert.Null(SystemUsage.GpuPercent(Array.Empty<(string, double)>()));
        Assert.Null(SystemUsage.GpuPercent(new[] { ("something_else", 10.0) }));
        Assert.Equal(100, SystemUsage.GpuPercent(new[] { ("pid_1_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 70.0), ("pid_2_luid_0x0_0x1_phys_0_eng_0_engtype_3D", 60.0) }));
    }

    [Fact]
    public void Texts_and_levels()
    {
        Assert.Equal("12%", SystemUsage.Percent(12.4));
        Assert.Equal("0%", SystemUsage.Percent(0.3));
        Assert.Equal("8.0 / 32.0 GB", SystemUsage.Memory(8UL << 30, 32UL << 30));
        Assert.Equal("20.9/31.1 GB", SystemUsage.MemoryShort((ulong)(20.9 * (1UL << 30)), (ulong)(31.1 * (1UL << 30))));
        Assert.Equal(UsageLevel.Normal, SystemUsage.Level(59));
        Assert.Equal(UsageLevel.Busy, SystemUsage.Level(60));
        Assert.Equal(UsageLevel.High, SystemUsage.Level(85));
        var s = new UsageSample(12, 8UL << 30, 32UL << 30, null);
        Assert.Equal(25, s.MemoryPercent);
        Assert.Contains("GPU not reported", SystemUsage.Describe(s));
    }
}
