namespace ScreenMate.Core.Monitoring;

/// <summary>一条 nvidia-smi 读数（温度 / 占用率 / 风扇 / 显存 / 功耗）。</summary>
/// <param name="Name">显卡名（与 DXGI 枚举出来的名字一致，可直接对上）。</param>
/// <param name="TemperatureCelsius">核心温度（°C）。</param>
/// <param name="UtilizationPercent">核心占用率（%）。</param>
/// <param name="FanPercent">风扇转速占最大转速的百分比（%）。</param>
/// <param name="MemoryUsedMb">已用显存（MB）。</param>
/// <param name="MemoryTotalMb">显存总量（MB）。</param>
/// <param name="PowerWatts">瞬时功耗（W）。</param>
public sealed record NvidiaGpuReading(
    string Name,
    double? TemperatureCelsius,
    double? UtilizationPercent,
    double? FanPercent,
    double? MemoryUsedMb,
    double? MemoryTotalMb,
    double? PowerWatts);

/// <summary>
/// 解析 <c>nvidia-smi --query-gpu=... --format=csv,noheader,nounits</c> 的输出。
///
/// <para>输出形如：
/// <c>NVIDIA GeForce RTX 4060 Laptop GPU, 56.57, 40, [N/A], 138, 8188, 3.24</c>。
/// 不支持的指标会是 <c>[N/A]</c>（笔记本显卡的风扇就是 N/A——风扇由整机控制），
/// 解析成 null，UI 上显示「—」，不当作 0。</para>
/// </summary>
public static class NvidiaSmiParser
{
    private static readonly string[] Columns =
    {
        "name",
        "temperature.gpu",
        "utilization.gpu",
        "fan.speed",
        "memory.used",
        "memory.total",
        "power.draw",
    };

    /// <summary>解析 CSV 文本；无法识别的行跳过。</summary>
    public static IReadOnlyList<NvidiaGpuReading> Parse(string? csv)
    {
        if (string.IsNullOrWhiteSpace(csv))
        {
            return Array.Empty<NvidiaGpuReading>();
        }

        var readings = new List<NvidiaGpuReading>();
        foreach (var rawLine in csv.Split('\n'))
        {
            var line = rawLine.Trim('\r', ' ', '\t');
            if (line.Length == 0)
            {
                continue;
            }

            var fields = line.Split(',');
            if (fields.Length < Columns.Length)
            {
                continue;
            }

            var name = fields[0].Trim();
            if (name.Length == 0)
            {
                continue;
            }

            readings.Add(new NvidiaGpuReading(
                name,
                ParseNumber(fields[1]),
                ParseNumber(fields[2]),
                ParseNumber(fields[3]),
                ParseNumber(fields[4]),
                ParseNumber(fields[5]),
                ParseNumber(fields[6])));
        }

        return readings;
    }

    private static double? ParseNumber(string? field)
    {
        if (string.IsNullOrWhiteSpace(field))
        {
            return null;
        }

        var text = field.Trim();
        if (text.StartsWith("[", StringComparison.Ordinal))
        {
            // [N/A] / [Not Supported] / [Unknown]
            return null;
        }

        if (!double.TryParse(text, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var value))
        {
            return null;
        }

        return value;
    }
}
