using System.Text.Json.Serialization;

namespace ScreenMate.Core.Monitoring;

/// <summary>一条温度读数。</summary>
/// <param name="Label">展示名（CPU / ACPI / 显卡名…）。</param>
/// <param name="Celsius">摄氏度。</param>
/// <param name="Source">来源标签：<c>CPU</c>（主板传感器）、<c>ACPI</c>（热区/机身温度）、<c>NVIDIA</c> 等。</param>
public sealed record TemperatureReading(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("celsius")] double Celsius,
    [property: JsonPropertyName("source")] string Source);

/// <summary>一条风扇读数。</summary>
/// <param name="Label">展示名（机箱 / 显卡名…）。</param>
/// <param name="Rpm">转速（RPM）。</param>
/// <param name="Source">来源标签。</param>
public sealed record FanReading(
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("rpm")] double Rpm,
    [property: JsonPropertyName("source")] string Source);

/// <summary>一块 GPU 的读数。</summary>
/// <param name="Name">显卡名（DXGI 枚举）。</param>
/// <param name="Vendor">厂商（NVIDIA / AMD / Intel…）。</param>
/// <param name="Index">DXGI 适配器序号。</param>
/// <param name="UtilizationPercent">占用率（%），无数据为 null。</param>
/// <param name="TemperatureCelsius">核心温度（°C），无数据为 null。</param>
/// <param name="TemperatureSource">温度来源标签（如 NVIDIA），无数据为 null。</param>
/// <param name="FanPercent">风扇转速百分比（%），无数据为 null（笔记本显卡常见）。</param>
/// <param name="MemoryUsedMb">已用显存（MB），无数据为 null。</param>
/// <param name="MemoryTotalMb">显存总量（MB），无数据为 null。</param>
/// <param name="PowerWatts">瞬时功耗（W），无数据为 null。</param>
public sealed record GpuReading(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("vendor")] string Vendor,
    [property: JsonPropertyName("index")] int Index,
    [property: JsonPropertyName("utilizationPercent")] double? UtilizationPercent,
    [property: JsonPropertyName("temperatureCelsius")] double? TemperatureCelsius,
    [property: JsonPropertyName("temperatureSource")] string? TemperatureSource,
    [property: JsonPropertyName("fanPercent")] double? FanPercent,
    [property: JsonPropertyName("memoryUsedMb")] double? MemoryUsedMb,
    [property: JsonPropertyName("memoryTotalMb")] double? MemoryTotalMb,
    [property: JsonPropertyName("powerWatts")] double? PowerWatts);

/// <summary>
/// 系统状态快照（数据桥 <c>system.stats</c> 的返回体）。
///
/// <para>快照是<b>不可变</b>的：采样在后台线程完成，UI 线程只读当前快照 →
/// 不存在「读到一半被改掉」的竞态（AGENTS.md：App 层不写可测逻辑，纯模型放 Core）。</para>
/// </summary>
public sealed record SystemSnapshot(
    [property: JsonPropertyName("cpuPercent")] double CpuPercent,
    [property: JsonPropertyName("memoryUsedMb")] double MemoryUsedMb,
    [property: JsonPropertyName("memoryTotalMb")] double MemoryTotalMb,
    [property: JsonPropertyName("temperatures")] IReadOnlyList<TemperatureReading> Temperatures,
    [property: JsonPropertyName("fans")] IReadOnlyList<FanReading> Fans,
    [property: JsonPropertyName("gpus")] IReadOnlyList<GpuReading> Gpus,
    [property: JsonPropertyName("sampledAt")] DateTimeOffset SampledAt)
{
    /// <summary>内存占用百分比（总量为 0 时为 0）。</summary>
    [JsonPropertyName("memoryPercent")]
    public double MemoryPercent => MemoryTotalMb > 0 ? Math.Clamp(MemoryUsedMb / MemoryTotalMb * 100d, 0, 100) : 0;

    /// <summary>空快照（还没采到样时返回，插件显示占位符）。</summary>
    public static SystemSnapshot Empty { get; } = new(
        0,
        0,
        0,
        Array.Empty<TemperatureReading>(),
        Array.Empty<FanReading>(),
        Array.Empty<GpuReading>(),
        DateTimeOffset.MinValue);
}
