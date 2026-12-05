namespace ScreenMate.Core.Monitoring;

/// <summary>GPU 厂商（按 PCI 厂商 id 判定）。</summary>
public static class GpuVendors
{
    /// <summary>NVIDIA。</summary>
    public const string Nvidia = "NVIDIA";

    /// <summary>AMD（含 ATI）。</summary>
    public const string Amd = "AMD";

    /// <summary>Intel。</summary>
    public const string Intel = "Intel";

    /// <summary>Microsoft（软件渲染器，宿主会直接过滤掉）。</summary>
    public const string Microsoft = "Microsoft";

    /// <summary>其它 / 未知。</summary>
    public const string Unknown = "其它";

    /// <summary>PCI 厂商 id → 厂商名。</summary>
    public static string FromVendorId(uint vendorId) => vendorId switch
    {
        0x10DE => Nvidia,
        0x1002 or 0x1022 => Amd,
        0x8086 => Intel,
        0x1414 => Microsoft,
        _ => Unknown,
    };
}

/// <summary>一块适配器的静态信息（DXGI 枚举的结果）。</summary>
/// <param name="Index">DXGI 适配器序号。</param>
/// <param name="Name">适配器名。</param>
/// <param name="Vendor">厂商名。</param>
/// <param name="Luid">LUID（与 PDH 计数器对应）。</param>
/// <param name="DedicatedVideoMemoryBytes">专用显存（独显显存 / 核显保留显存）。</param>
/// <param name="SharedSystemMemoryBytes">共享显存上限。</param>
public sealed record GpuAdapterDescriptor(
    int Index,
    string Name,
    string Vendor,
    GpuLuid Luid,
    ulong DedicatedVideoMemoryBytes,
    ulong SharedSystemMemoryBytes);

/// <summary>
/// 把「DXGI 适配器列表 + 各路数据源」拼成给插件看的 GPU 读数列表。
///
/// <para>拼装规则（每块 GPU 独立成一条，缺数据就是 null → UI 显示「—」，不猜）：
/// <list type="bullet">
/// <item>占用率 ← PDH <c>\GPU Engine(*)</c> 按 LUID 聚合；</item>
/// <item>显存总量 ← DXGI 的专用显存；已用 ← PDH <c>\GPU Adapter Memory(*)</c>；</item>
/// <item>温度 / 风扇 / 功耗 ← nvidia-smi（按名字对上，只在 NVIDIA 卡上有）；</item>
/// <item>拿不到任何数据的适配器也要列出来（名字可见，其余显示「—」）。</item>
/// </list></para>
///
/// <para>纯逻辑放 Core：拼装规则（哪个源覆盖哪个源、名字怎么对）是可测的，
/// App 层只负责把各路原始数据取回来（AGENTS.md：App 层不写可测逻辑）。</para>
/// </summary>
public static class GpuSnapshotBuilder
{
    /// <summary>拼装 GPU 读数列表。</summary>
    public static IReadOnlyList<GpuReading> Build(
        IReadOnlyList<GpuAdapterDescriptor> adapters,
        IReadOnlyList<NvidiaGpuReading> nvidiaReadings,
        IReadOnlyDictionary<GpuLuid, double> utilizationByLuid,
        IReadOnlyDictionary<GpuLuid, long> dedicatedUsageByLuid,
        IReadOnlyDictionary<GpuLuid, long> sharedUsageByLuid)
    {
        var result = new List<GpuReading>(adapters.Count);

        foreach (var adapter in adapters)
        {
            var nvidia = MatchNvidia(adapter.Name, nvidiaReadings);

            var utilization = utilizationByLuid.TryGetValue(adapter.Luid, out var util) ? util : (double?)null;

            // NVIDIA 卡：PDH 没有实例（GPU 完全空闲、没有任何进程用过）时用 nvidia-smi 兜底。
            if (!utilization.HasValue && nvidia is not null)
            {
                utilization = nvidia.UtilizationPercent;
            }
            var dedicatedUsed = dedicatedUsageByLuid.TryGetValue(adapter.Luid, out var used) && used > 0 ? used : (long?)null;

            double? memoryTotalMb = adapter.DedicatedVideoMemoryBytes > 0
                ? adapter.DedicatedVideoMemoryBytes / 1024d / 1024d
                : null;

            // 核显的「已用显存」报的是共享内存用量，不是专用显存用量 → 别混着显示。
            if (adapter.DedicatedVideoMemoryBytes == 0
                && sharedUsageByLuid.TryGetValue(adapter.Luid, out var shared)
                && shared > 0)
            {
                dedicatedUsed = shared;
            }

            double? memoryUsedMb = dedicatedUsed.HasValue ? dedicatedUsed.Value / 1024d / 1024d : null;

            // nvidia-smi 的显存读数比 PDH 权威（PDH 的核显口径不同），有就用它覆盖。
            if (nvidia is not null)
            {
                if (nvidia.MemoryUsedMb.HasValue)
                {
                    memoryUsedMb = nvidia.MemoryUsedMb;
                }

                if (nvidia.MemoryTotalMb.HasValue)
                {
                    memoryTotalMb = nvidia.MemoryTotalMb;
                }
            }

            result.Add(new GpuReading(
                adapter.Name,
                adapter.Vendor,
                adapter.Index,
                utilization,
                nvidia?.TemperatureCelsius,
                nvidia is null ? null : "NVIDIA",
                nvidia?.FanPercent,
                memoryUsedMb,
                memoryTotalMb,
                nvidia?.PowerWatts));
        }

        return result;
    }

    private static NvidiaGpuReading? MatchNvidia(string name, IReadOnlyList<NvidiaGpuReading> readings)
    {
        foreach (var reading in readings)
        {
            if (string.Equals(reading.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                return reading;
            }
        }

        return null;
    }
}
