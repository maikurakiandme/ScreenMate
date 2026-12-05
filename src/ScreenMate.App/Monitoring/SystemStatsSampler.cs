using ScreenMate.App.Interop;
using ScreenMate.Core.Monitoring;

namespace ScreenMate.App.Monitoring;

/// <summary>
/// 采集系统状态快照（CPU / 内存 / 温度 / 风扇 / 各块 GPU）。
///
/// <para>数据源分工（为什么这么组合）：
/// <list type="bullet">
/// <item><b>CPU / 内存</b>：Win32（<c>GetSystemTimes</c> / <c>GlobalMemoryStatusEx</c>），零成本；</item>
/// <item><b>GPU 名字 / 显存 / LUID</b>：DXGI 枚举（<see cref="DxgiAdapters"/>）；</item>
/// <item><b>GPU 占用率 / 显存占用</b>：PDH 性能计数器（<see cref="PdhCounterSet"/>）；</item>
/// <item><b>GPU 温度 / 风扇 / 功耗</b>：nvidia-smi（只有 NVIDIA 有）；</item>
/// <item><b>机箱风扇转速</b>：WMI <c>Win32_Fan</c>；</item>
/// <item><b>CPU 温度</b>：WMI 主板传感器（桌面）或 PDH 热区（笔记本=机身温度）。</item>
/// </list></para>
///
/// <para>慢数据源（nvidia-smi、WMI）单次要几十毫秒 → 按 <see cref="SlowSampleInterval"/> 节流，
/// 快的（PDH、DXGI、Win32）每次都采。</para>
/// </summary>
public sealed class SystemStatsSampler : IDisposable
{
    /// <summary>慢数据源的刷新间隔（nvidia-smi + WMI）。</summary>
    private static readonly TimeSpan SlowSampleInterval = TimeSpan.FromSeconds(5);

    private const string GpuEngineCounter = @"\GPU Engine(*)\Utilization Percentage";
    private const string GpuDedicatedMemoryCounter = @"\GPU Adapter Memory(*)\Dedicated Usage";
    private const string GpuSharedMemoryCounter = @"\GPU Adapter Memory(*)\Shared Usage";
    private const string ThermalZoneCounter = @"\Thermal Zone Information(*)\Temperature";
    private const string ThermalZoneHighPrecisionCounter = @"\Thermal Zone Information(*)\High Precision Temperature";

    private readonly PdhCounterSet? _pdh;
    private DateTimeOffset _lastSlowSample = DateTimeOffset.MinValue;
    private IReadOnlyList<NvidiaGpuReading> _nvidia = Array.Empty<NvidiaGpuReading>();
    private IReadOnlyList<FanReading> _fans = Array.Empty<FanReading>();
    private IReadOnlyList<TemperatureReading> _wmiTemperatures = Array.Empty<TemperatureReading>();
    private bool _disposed;

    public SystemStatsSampler()
    {
        _pdh = PdhCounterSet.TryOpen(
            GpuEngineCounter,
            GpuDedicatedMemoryCounter,
            GpuSharedMemoryCounter,
            ThermalZoneCounter,
            ThermalZoneHighPrecisionCounter);
    }

    /// <summary>采一轮快照。</summary>
    public SystemSnapshot Sample()
    {
        var (cpuPercent, totalBytes, availableBytes) = SystemStats.Sample();

        var adapters = DxgiAdapters.Enumerate();

        var engineSamples = Array.Empty<PdhCounterValue>();
        var dedicatedUsage = new Dictionary<GpuLuid, long>();
        var sharedUsage = new Dictionary<GpuLuid, long>();
        var zoneTemperatures = new List<TemperatureReading>();

        if (_pdh is not null)
        {
            _pdh.Collect();
            engineSamples = _pdh.Read(GpuEngineCounter).ToArray();
            CollectMemoryUsage(_pdh.Read(GpuDedicatedMemoryCounter), dedicatedUsage);
            CollectMemoryUsage(_pdh.Read(GpuSharedMemoryCounter), sharedUsage);
            zoneTemperatures = ReadZoneTemperatures(_pdh);
        }
        var utilization = GpuEngineAggregator.Aggregate(
            engineSamples.Select(v => new GpuEngineSample(v.InstanceName, v.Value)));

        RefreshSlowSources();

        var gpus = GpuSnapshotBuilder.Build(adapters, _nvidia, utilization, dedicatedUsage, sharedUsage);

        var temperatures = new List<TemperatureReading>();
        temperatures.AddRange(_wmiTemperatures);
        if (temperatures.Count == 0)
        {
            temperatures.AddRange(zoneTemperatures);
        }

        return new SystemSnapshot(
            cpuPercent,
            (totalBytes - availableBytes) / 1024d / 1024d,
            totalBytes / 1024d / 1024d,
            temperatures,
            _fans,
            gpus,
            DateTimeOffset.UtcNow);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _pdh?.Dispose();
    }

    /// <summary>慢数据源（nvidia-smi / WMI）：超过 5 秒才真的去查一次。</summary>
    private void RefreshSlowSources()
    {
        var now = DateTimeOffset.UtcNow;
        if (now - _lastSlowSample < SlowSampleInterval)
        {
            return;
        }

        _lastSlowSample = now;
        _nvidia = NvidiaSmi.Query();
        _fans = WmiSensors.ReadFans();
        _wmiTemperatures = WmiSensors.ReadTemperatures();
    }

    private static void CollectMemoryUsage(IReadOnlyList<PdhCounterValue> values, Dictionary<GpuLuid, long> target)
    {
        foreach (var value in values)
        {
            if (value.Status != 0 || double.IsNaN(value.Value))
            {
                continue;
            }

            if (!GpuLuid.TryParse(value.InstanceName, out var luid))
            {
                continue;
            }

            target[luid] = (long)value.Value;
        }
    }

    /// <summary>读 ACPI 热区温度（笔记本上是机身温度，不是 CPU 封装温度）。</summary>
    private static List<TemperatureReading> ReadZoneTemperatures(PdhCounterSet pdh)
    {
        var readings = new List<TemperatureReading>();

        // 优先用高精度计数（0.1 K），没有就用普通计数（1 K）。
        var high = pdh.Has(ThermalZoneHighPrecisionCounter)
            ? pdh.Read(ThermalZoneHighPrecisionCounter)
            : Array.Empty<PdhCounterValue>();

        if (high.Count > 0)
        {
            foreach (var value in high)
            {
                if (value.Status != 0 || double.IsNaN(value.Value))
                {
                    continue;
                }

                var celsius = ThermalMath.TenthsOfKelvinToCelsius(value.Value);
                if (celsius is not null)
                {
                    readings.Add(new TemperatureReading("ACPI", celsius.Value, "ACPI"));
                }
            }

            return readings;
        }

        foreach (var value in pdh.Read(ThermalZoneCounter))
        {
            if (value.Status != 0 || double.IsNaN(value.Value))
            {
                continue;
            }

            var celsius = ThermalMath.KelvinToCelsius(value.Value);
            if (celsius is not null)
            {
                readings.Add(new TemperatureReading("ACPI", celsius.Value, "ACPI"));
            }
        }

        return readings;
    }
}
