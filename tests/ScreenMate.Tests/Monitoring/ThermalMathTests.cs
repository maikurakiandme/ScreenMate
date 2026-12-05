using ScreenMate.Core.Monitoring;

namespace ScreenMate.Tests;

/// <summary>温度单位换算与坏数据过滤（三套单位混用会差 10~1000 倍）。</summary>
public class ThermalMathTests
{
    [Fact]
    public void 开尔文转摄氏度()
    {
        Assert.Equal(73.9, ThermalMath.KelvinToCelsius(347)!.Value, 1);
    }

    [Fact]
    public void 零点一开尔文转摄氏度()
    {
        // 3472 = 347.2 K ≈ 74.1 °C（PDH 高精度计数器）
        Assert.Equal(74.1, ThermalMath.TenthsOfKelvinToCelsius(3472)!.Value, 1);
    }

    [Fact]
    public void 超出合理范围当作坏数据丢掉()
    {
        Assert.Null(ThermalMath.KelvinToCelsius(0));
        Assert.Null(ThermalMath.TenthsOfKelvinToCelsius(0));
        Assert.Null(ThermalMath.KelvinToCelsius(1000));
    }
}

/// <summary>nvidia-smi CSV 解析（[N/A] → null，UI 显示「—」而不是 0）。</summary>
public class NvidiaSmiParserTests
{
    [Fact]
    public void 解析完整的读数()
    {
        var readings = NvidiaSmiParser.Parse(
            "NVIDIA GeForce RTX 4060 Laptop GPU, 56.57, 40, 45, 138, 8188, 3.24");

        var gpu = Assert.Single(readings);
        Assert.Equal("NVIDIA GeForce RTX 4060 Laptop GPU", gpu.Name);
        Assert.Equal(56.57, gpu.TemperatureCelsius!.Value, 2);
        Assert.Equal(40, gpu.UtilizationPercent!.Value, 2);
        Assert.Equal(45, gpu.FanPercent!.Value, 2);
        Assert.Equal(138, gpu.MemoryUsedMb!.Value, 2);
        Assert.Equal(8188, gpu.MemoryTotalMb!.Value, 2);
        Assert.Equal(3.24, gpu.PowerWatts!.Value, 2);
    }

    [Fact]
    public void 不支持的指标解析为null()
    {
        var readings = NvidiaSmiParser.Parse(
            "NVIDIA GeForce RTX 4060 Laptop GPU, 54.28, 0, [N/A], 62, 8188, 1.54");

        var gpu = Assert.Single(readings);
        Assert.Null(gpu.FanPercent);
        Assert.Equal(54.28, gpu.TemperatureCelsius!.Value, 2);
    }

    [Fact]
    public void 多块显卡逐行解析()
    {
        var readings = NvidiaSmiParser.Parse(
            "NVIDIA GeForce RTX 4060, 50, 10, [N/A], 100, 8000, 1\nNVIDIA GeForce RTX 4090, 60, 20, 30, 200, 24000, 200");

        Assert.Equal(2, readings.Count);
        Assert.Equal("NVIDIA GeForce RTX 4060", readings[0].Name);
        Assert.Equal("NVIDIA GeForce RTX 4090", readings[1].Name);
        Assert.Equal(30, readings[1].FanPercent!.Value, 2);
    }

    [Fact]
    public void 空输入返回空列表()
    {
        Assert.Empty(NvidiaSmiParser.Parse(null));
        Assert.Empty(NvidiaSmiParser.Parse("   "));
    }
}
