namespace ScreenMate.Core.Monitoring;

/// <summary>一条 GPU 引擎性能计数器样本（实例名 + 值）。</summary>
/// <param name="InstanceName">形如 <c>pid_1234_luid_0x00000000_0x00014327_phys_0_eng_0_engtype_3D</c>。</param>
/// <param name="Value">占用率百分比（0..100）。</param>
public readonly record struct GpuEngineSample(string InstanceName, double Value);

/// <summary>
/// 把「每进程 × 每引擎」的 GPU 占用率聚合成「每块 GPU」的占用率。
///
/// <para>Windows 只提供按进程拆分的 <c>\GPU Engine(*)\Utilization Percentage</c> 计数器，
/// 任务管理器上的「GPU 占用」也是聚合出来的。聚合规则（与任务管理器一致）：
/// <list type="bullet">
/// <item>同一块 GPU、同一类引擎 → <b>跨进程求和</b>（多个进程都在用 3D 引擎，累加）；</item>
/// <item>同一块 GPU、不同类引擎（3D / Copy / Compute / Video）→ <b>取最大值</b>，
/// 不做累加——否则一块卡同时跑 3D 和视频解码时会被算成 200%。</item>
/// <item>结果钳到 0..100。</item>
/// </list></para>
/// </summary>
public static class GpuEngineAggregator
{
    /// <summary>聚合出每块 GPU（LUID）的占用率百分比。</summary>
    public static IReadOnlyDictionary<GpuLuid, double> Aggregate(IEnumerable<GpuEngineSample> samples)
    {
        var byLuid = new Dictionary<GpuLuid, Dictionary<string, double>>();

        foreach (var sample in samples)
        {
            if (double.IsNaN(sample.Value) || sample.Value <= 0)
            {
                continue;
            }

            if (!GpuLuid.TryParse(sample.InstanceName, out var luid))
            {
                continue;
            }

            if (!byLuid.TryGetValue(luid, out var engines))
            {
                engines = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                byLuid[luid] = engines;
            }

            var engine = EngineTypeOf(sample.InstanceName);
            engines[engine] = engines.TryGetValue(engine, out var current) ? current + sample.Value : sample.Value;
        }

        var result = new Dictionary<GpuLuid, double>();
        foreach (var (luid, engines) in byLuid)
        {
            var best = 0d;
            foreach (var value in engines.Values)
            {
                if (value > best)
                {
                    best = value;
                }
            }

            result[luid] = Math.Clamp(best, 0, 100);
        }

        return result;
    }

    /// <summary>取实例名里的引擎类型（<c>engtype_</c> 之后的全部内容，如 3D / Copy / Video Decode 0）。</summary>
    public static string EngineTypeOf(string? instanceName)
    {
        if (string.IsNullOrEmpty(instanceName))
        {
            return "unknown";
        }

        var marker = instanceName.IndexOf("engtype_", StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
        {
            return "unknown";
        }

        var value = instanceName[(marker + "engtype_".Length)..].Trim();
        return value.Length == 0 ? "unknown" : value;
    }
}
