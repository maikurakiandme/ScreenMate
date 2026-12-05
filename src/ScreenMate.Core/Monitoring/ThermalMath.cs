namespace ScreenMate.Core.Monitoring;

/// <summary>
/// 温度换算与合理性校验。
///
/// <para>Windows 上温度有三套单位，混用会差 10 倍甚至 1000 倍，全部在这里收口：
/// <list type="bullet">
/// <item>PDH <c>\Thermal Zone Information(*)\Temperature</c> → <b>开尔文</b>（本机实测 347 K ≈ 73.9 °C）；</item>
/// <item>PDH <c>\Thermal Zone Information(*)\High Precision Temperature</c> → <b>0.1 开尔文</b>（3472 = 347.2 K）；</item>
/// <item>WMI <c>MSAcpi_ThermalZoneTemperature</c> / <c>MSFT_MotherboardTemperature</c> → <b>0.1 开尔文</b>。</item>
/// </list></para>
///
/// <para>ACPI 热区在笔记本上报的是<b>机身/散热区温度</b>，不是 CPU 封装温度；
/// 桌面主板才有真 CPU 温度（<c>MSFT_MotherboardTemperature</c>）。两者来源不同，
/// 所以快照里必须带 <c>Source</c> 标签，UI 上要标出来，不能混为一谈。</para>
/// </summary>
public static class ThermalMath
{
    /// <summary>开尔文 → 摄氏度。超出合理范围返回 null。</summary>
    public static double? KelvinToCelsius(double kelvin)
    {
        var celsius = kelvin - 273.15;
        return IsPlausible(celsius) ? Math.Round(celsius, 1) : null;
    }

    /// <summary>0.1 开尔文 → 摄氏度。超出合理范围返回 null。</summary>
    public static double? TenthsOfKelvinToCelsius(double tenths)
    {
        return KelvinToCelsius(tenths / 10d);
    }

    /// <summary>摄氏度的合理区间（低于 -30 或高于 120 一律当作坏数据丢弃）。</summary>
    public static bool IsPlausible(double celsius) => celsius is >= -30 and <= 120;
}
