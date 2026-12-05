using ScreenMate.Core.Monitoring;

namespace ScreenMate.Tests;

/// <summary>
/// GPU 读数的拼装规则：哪个源覆盖哪个源、缺数据怎么办。
/// </summary>
public class GpuSnapshotBuilderTests
{
    private static readonly GpuLuid NvidiaLuid = new(0, 0x00016263);
    private static readonly GpuLuid AmdLuid = new(0, 0x00014327);

    private static GpuAdapterDescriptor Adapter(int index, string name, string vendor, GpuLuid luid, ulong dedicatedMb) =>
        new(index, name, vendor, luid, dedicatedMb * 1024UL * 1024UL * 1024UL, 16UL * 1024 * 1024 * 1024);

    [Fact]
    public void nvidia读数覆盖温度风扇功耗与显存()
    {
        var adapters = new[]
        {
            Adapter(0, "NVIDIA GeForce RTX 4060 Laptop GPU", "NVIDIA", NvidiaLuid, 7956),
        };

        var nvidia = new[]
        {
            new NvidiaGpuReading("NVIDIA GeForce RTX 4060 Laptop GPU", 54.3, 12, null, 62, 8188, 1.4),
        };

        var gpus = GpuSnapshotBuilder.Build(
            adapters,
            nvidia,
            new Dictionary<GpuLuid, double>(),
            new Dictionary<GpuLuid, long>(),
            new Dictionary<GpuLuid, long>());

        var gpu = Assert.Single(gpus);
        Assert.Equal(54.3, gpu.TemperatureCelsius!.Value, 2);
        Assert.Equal("NVIDIA", gpu.TemperatureSource);
        Assert.Null(gpu.FanPercent);
        Assert.Equal(1.4, gpu.PowerWatts!.Value, 2);
        Assert.Equal(62, gpu.MemoryUsedMb!.Value, 2);
        Assert.Equal(8188, gpu.MemoryTotalMb!.Value, 2);
        // PDH 没有实例 → 用 nvidia-smi 的占用率兜底。
        Assert.Equal(12, gpu.UtilizationPercent!.Value, 2);
    }

    [Fact]
    public void 非nvidia显卡用PDH占用率与显存()
    {
        var adapters = new[]
        {
            Adapter(0, "AMD Radeon 780M Graphics", "AMD", AmdLuid, 415),
        };

        var gpus = GpuSnapshotBuilder.Build(
            adapters,
            Array.Empty<NvidiaGpuReading>(),
            new Dictionary<GpuLuid, double> { [AmdLuid] = 7.5 },
            new Dictionary<GpuLuid, long> { [AmdLuid] = 390 * 1024 * 1024 },
            new Dictionary<GpuLuid, long>());

        var gpu = Assert.Single(gpus);
        Assert.Equal("AMD", gpu.Vendor);
        Assert.Equal(7.5, gpu.UtilizationPercent!.Value, 2);
        Assert.Equal(390, gpu.MemoryUsedMb!.Value, 1);
        Assert.Null(gpu.TemperatureCelsius);
        Assert.Null(gpu.PowerWatts);
    }

    [Fact]
    public void 没有任何数据的显卡也要列出来()
    {
        var adapters = new[]
        {
            Adapter(0, "Some GPU", "其它", new GpuLuid(0, 1), 0),
        };

        var gpus = GpuSnapshotBuilder.Build(
            adapters,
            Array.Empty<NvidiaGpuReading>(),
            new Dictionary<GpuLuid, double>(),
            new Dictionary<GpuLuid, long>(),
            new Dictionary<GpuLuid, long>());

        var gpu = Assert.Single(gpus);
        Assert.Equal("Some GPU", gpu.Name);
        Assert.Null(gpu.UtilizationPercent);
        Assert.Null(gpu.MemoryTotalMb);
    }

    [Fact]
    public void 核显没有专用显存时用共享内存用量()
    {
        var adapters = new[]
        {
            Adapter(0, "核显", "AMD", AmdLuid, 0),
        };

        var gpus = GpuSnapshotBuilder.Build(
            adapters,
            Array.Empty<NvidiaGpuReading>(),
            new Dictionary<GpuLuid, double>(),
            new Dictionary<GpuLuid, long>(),
            new Dictionary<GpuLuid, long> { [AmdLuid] = 512 * 1024 * 1024 });

        var gpu = Assert.Single(gpus);
        Assert.Equal(512, gpu.MemoryUsedMb!.Value, 1);
    }
}
