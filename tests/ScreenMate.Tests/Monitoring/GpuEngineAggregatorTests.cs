using ScreenMate.Core.Monitoring;

namespace ScreenMate.Tests;

/// <summary>
/// GPU 占用率的聚合规则（docs/design/33-system-monitor-plugin.md）。
///
/// <para>钉住三件事：跨进程要<b>相加</b>（多个进程同时用 3D 引擎）、
/// 跨引擎类型要<b>取最大</b>（不能把 3D + 视频解码加成 200%）、
/// 结果钳在 0..100。</para>
/// </summary>
public class GpuEngineAggregatorTests
{
    private const string NvidiaLuid = "pid_100_luid_0x00000000_0x00016263_phys_0_eng_0_engtype_3D";
    private const string AmdLuid = "pid_100_luid_0x00000000_0x00014327_phys_0_eng_0_engtype_3D";

    [Fact]
    public void 同一块卡同一引擎跨进程相加()
    {
        var samples = new[]
        {
            new GpuEngineSample(NvidiaLuid, 30),
            new GpuEngineSample("pid_200_luid_0x00000000_0x00016263_phys_0_eng_0_engtype_3D", 25),
        };

        var result = GpuEngineAggregator.Aggregate(samples);

        Assert.Equal(55, result[new GpuLuid(0, 0x00016263)], 3);
    }

    [Fact]
    public void 不同引擎类型取最大值不相加()
    {
        var samples = new[]
        {
            new GpuEngineSample(NvidiaLuid, 40),
            new GpuEngineSample("pid_100_luid_0x00000000_0x00016263_phys_0_eng_1_engtype_Copy", 30),
            new GpuEngineSample("pid_100_luid_0x00000000_0x00016263_phys_0_eng_9_engtype_Video Decode 0", 60),
        };

        var result = GpuEngineAggregator.Aggregate(samples);

        // 3D 40 / Copy 30 / Video 60 → 取 60，不加成 130。
        Assert.Equal(60, result[new GpuLuid(0, 0x00016263)], 3);
    }

    [Fact]
    public void 不同显卡分开统计()
    {
        var samples = new[]
        {
            new GpuEngineSample(NvidiaLuid, 12),
            new GpuEngineSample(AmdLuid, 80),
        };

        var result = GpuEngineAggregator.Aggregate(samples);

        Assert.Equal(12, result[new GpuLuid(0, 0x00016263)], 3);
        Assert.Equal(80, result[new GpuLuid(0, 0x00014327)], 3);
    }

    [Fact]
    public void 结果钳在0到100()
    {
        var samples = new[]
        {
            new GpuEngineSample(NvidiaLuid, 80),
            new GpuEngineSample("pid_200_luid_0x00000000_0x00016263_phys_0_eng_0_engtype_3D", 70),
        };

        var result = GpuEngineAggregator.Aggregate(samples);

        Assert.Equal(100, result[new GpuLuid(0, 0x00016263)], 3);
    }

    [Fact]
    public void 零值与坏数据不参与统计()
    {
        var samples = new[]
        {
            new GpuEngineSample(NvidiaLuid, 0),
            new GpuEngineSample(NvidiaLuid, double.NaN),
            new GpuEngineSample("没有luid的实例", 42),
        };

        Assert.Empty(GpuEngineAggregator.Aggregate(samples));
    }

    [Fact]
    public void 引擎类型从实例名里取()
    {
        Assert.Equal("3D", GpuEngineAggregator.EngineTypeOf(NvidiaLuid));
        // PDH 实例名里的引擎类型是小写的；聚合时按不区分大小写分组。
        Assert.Equal("video decode 0", GpuEngineAggregator.EngineTypeOf("pid_1_luid_0x00000000_0x1_phys_0_eng_9_engtype_video decode 0"));
        Assert.Equal("unknown", GpuEngineAggregator.EngineTypeOf("没有引擎类型"));
    }
}

/// <summary>LUID 解析：PDH 实例名 ↔ DXGI 枚举之间的关联键。</summary>
public class GpuLuidTests
{
    [Fact]
    public void 从实例名解析出luid()
    {
        Assert.True(GpuLuid.TryParse("pid_11228_luid_0x00000000_0x00014327_phys_0_eng_0_engtype_3D", out var luid));
        Assert.Equal(new GpuLuid(0, 0x00014327), luid);
    }

    [Fact]
    public void 解析不出来时返回false()
    {
        Assert.False(GpuLuid.TryParse("pid_1_eng_0", out _));
        Assert.False(GpuLuid.TryParse(null, out _));
        Assert.False(GpuLuid.TryParse("", out _));
        Assert.False(GpuLuid.TryParse("pid_1_luid_0xZZ_0x1", out _));
    }

    [Fact]
    public void 打印格式与实例名一致()
    {
        Assert.Equal("0x00000000_0x00014327", new GpuLuid(0, 0x00014327).ToString());
    }
}
