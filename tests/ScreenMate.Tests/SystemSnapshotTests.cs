using System.Text.Json;
using ScreenMate.Core.Monitoring;

namespace ScreenMate.Tests;

/// <summary>
/// 系统快照的「缺数据不写 0」契约（docs/research/09 补测优先级 #4）：
/// 拿不到的读数必须是 null，不能伪装成 0（0 与「没测到」是两回事，docs/design/33）。
/// </summary>
public class SystemSnapshotTests
{
    [Fact]
    public void MemoryPercent_ComputesUsedOverTotal()
    {
        var snapshot = new SystemSnapshot(
            CpuPercent: 3, MemoryUsedMb: 8192, MemoryTotalMb: 16384,
            Array.Empty<TemperatureReading>(), Array.Empty<FanReading>(), Array.Empty<GpuReading>(),
            DateTimeOffset.MinValue);

        Assert.Equal(50, snapshot.MemoryPercent);
    }

    [Fact]
    public void MemoryPercent_ClampsToZeroThroughHundred()
    {
        SystemSnapshot With(double used, double total) => new(
            0, used, total,
            Array.Empty<TemperatureReading>(), Array.Empty<FanReading>(), Array.Empty<GpuReading>(),
            DateTimeOffset.MinValue);

        Assert.Equal(0, With(-5, 16384).MemoryPercent);
        Assert.Equal(100, With(20000, 16384).MemoryPercent);
    }

    [Fact]
    public void MemoryPercent_ZeroTotal_ReturnsZeroInsteadOfNaN()
    {
        var snapshot = new SystemSnapshot(
            0, 8192, 0,
            Array.Empty<TemperatureReading>(), Array.Empty<FanReading>(), Array.Empty<GpuReading>(),
            DateTimeOffset.MinValue);

        Assert.Equal(0, snapshot.MemoryPercent);
    }

    [Fact]
    public void GpuReading_MissingDataStaysNullThroughJson()
    {
        var gpu = new GpuReading("RTX 4060", "NVIDIA", 0, null, null, null, null, null, null, null);

        var json = JsonSerializer.Serialize(gpu);
        Assert.Contains("\"utilizationPercent\":null", json);
        Assert.Contains("\"temperatureCelsius\":null", json);
        Assert.Contains("\"fanPercent\":null", json);

        var roundTrip = JsonSerializer.Deserialize<GpuReading>(json)!;
        Assert.Null(roundTrip.UtilizationPercent);
        Assert.Null(roundTrip.TemperatureCelsius);
        Assert.Null(roundTrip.TemperatureSource);
        Assert.Null(roundTrip.FanPercent);
        Assert.Null(roundTrip.MemoryUsedMb);
        Assert.Null(roundTrip.MemoryTotalMb);
        Assert.Null(roundTrip.PowerWatts);
    }

    [Fact]
    public void Empty_IsAllEmpty()
    {
        Assert.Empty(SystemSnapshot.Empty.Temperatures);
        Assert.Empty(SystemSnapshot.Empty.Fans);
        Assert.Empty(SystemSnapshot.Empty.Gpus);
        Assert.Equal(DateTimeOffset.MinValue, SystemSnapshot.Empty.SampledAt);
    }
}
