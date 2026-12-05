namespace ScreenMate.Core.Monitoring;

/// <summary>
/// GPU 适配器的 LUID —— DXGI 枚举与 PDH 性能计数器之间唯一的关联键。
///
/// <para>Windows 的 GPU 性能计数器实例名里带 LUID，形如
/// <c>pid_1234_luid_0x00000000_0x00014327_phys_0_eng_0_engtype_3D</c>；
/// 前半段是 <b>HighPart</b>、后半段是 <b>LowPart</b>
/// （与 DXGI 的 <c>DXGI_ADAPTER_DESC1.AdapterLuid</c> 字段顺序一致：
/// <c>LUID { DWORD LowPart; LONG HighPart; }</c>，打印时先 High 后 Low）。
/// 2026-12-06 本机实测：两个 LUID（0x00014327 / 0x00016263）分别对应 RTX 4060 与
/// Radeon 780M，与 DXGI 枚举一致。</para>
/// </summary>
public readonly record struct GpuLuid(uint HighPart, uint LowPart)
{
    /// <summary>与 PDH 实例名里同样的写法，便于日志对照。</summary>
    public override string ToString() => $"0x{HighPart:X8}_0x{LowPart:X8}";

    /// <summary>从 PDH 计数器实例名里抠出 LUID；解析不出来返回 false。</summary>
    public static bool TryParse(string? instanceName, out GpuLuid luid)
    {
        luid = default;
        if (string.IsNullOrEmpty(instanceName))
        {
            return false;
        }

        var marker = instanceName.IndexOf("luid_", StringComparison.OrdinalIgnoreCase);
        if (marker < 0)
        {
            return false;
        }

        // 形如 0x00000000_0x00014327_phys_0_eng_0_engtype_3D
        var rest = instanceName.AsSpan(marker + 5);
        var firstEnd = rest.IndexOf('_');
        if (firstEnd <= 0)
        {
            return false;
        }

        var high = rest[..firstEnd];
        var tail = rest[(firstEnd + 1)..];
        var secondEnd = tail.IndexOf('_');
        var low = secondEnd < 0 ? tail : tail[..secondEnd];

        if (!TryParseHex(high, out var highPart) || !TryParseHex(low, out var lowPart))
        {
            return false;
        }

        luid = new GpuLuid(highPart, lowPart);
        return true;
    }

    private static bool TryParseHex(ReadOnlySpan<char> text, out uint value)
    {
        value = 0;
        var span = text;
        if (span.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
        {
            span = span[2..];
        }

        return uint.TryParse(span, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out value);
    }
}
