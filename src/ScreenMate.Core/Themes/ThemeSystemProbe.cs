using System.Globalization;
using Microsoft.Win32;

namespace ScreenMate.Core.Themes;

/// <summary>
/// 读系统的深浅色与强调色（注册表，无 UI 依赖）。
///
/// <para><b>为什么读注册表而不是用 API</b>：
/// ① 系统的「应用深浅色」在 <c>HKCU\...\Themes\Personalize\AppsUseLightTheme</c>（DWORD，1 = 浅色）；
/// ② 强调色在 <c>HKCU\...\Explorer\Accent\AccentPalette</c>（二进制调色板，见 <see cref="ThemeAccentPalette" />）；
/// ③ 高对比度在 <c>HKCU\Control Panel\Accessibility\HighContrast\Flags</c> ——
///    **是 HCF_* 位掩码，而且本机实测是字符串 "127"**（不是「DWORD，1 = 开启」；
///    判据是 bit0 = HCF_HIGHCONTRASTON，见 <see cref="IsHighContrastFlags" />）。
/// 这三处都是 Win32 自己读的地方，值最权威。</para>
///
/// <para><b>注意</b>：Win32 <b>没有</b> <c>SPI_GETACCENTCOLOR</c> 这个常量
/// （0x2000 是 <c>SPI_GETFOREGROUNDLOCKTIMEOUT</c>，别拿它当颜色读）。
/// 想用官方 API 得走 WinRT 的 <c>UISettings</c>，那要求把工程改成 <c>net10.0-windows10.x</c> —— 不值得。</para>
///
/// <para>读不到就返回 null / 默认值，**绝不能抛异常**：主题读不出来不该影响软件启动。</para>
/// </summary>
public static class ThemeSystemProbe
{
    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AccentKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent";
    private const string HighContrastKey = @"Control Panel\Accessibility\HighContrast";

    /// <summary>
    /// 系统是不是浅色（应用级）。
    /// </summary>
    /// <remarks>读不到时按**深色**处理：与 Windows 自己的默认一致，且深色更保险（白底黑字仍然可读）。</remarks>
    /// <returns>系统是不是浅色。</returns>
    public static bool IsSystemLight()
    {
        var value = ReadDword(PersonalizeKey, "AppsUseLightTheme");
        return value is 1;
    }

    /// <summary>
    /// 系统的强调色。
    /// </summary>
    /// <returns>强调色；读不到返回 null（调用方用 token 默认值兜底）。</returns>
    public static ThemeColor? ReadAccentColor()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(AccentKey);
            if (key?.GetValue("AccentPalette") is not byte[] data)
            {
                return null;
            }

            return ThemeAccentPalette.TryReadAccent(data, out var accent) ? accent : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>高对比度标志位（<c>HCF_HIGHCONTRASTON</c>）。</summary>
    private const int HcfHighContrastOn = 0x0001;

    /// <summary>
    /// 系统是不是开启了高对比度。
    /// </summary>
    /// <remarks>高对比度下应该尊重系统配色，不要注入自己的强调色与表面色。</remarks>
    /// <returns>是不是高对比度。</returns>
    public static bool IsHighContrast() => IsHighContrastFlags(ReadDword(HighContrastKey, "Flags"));

    /// <summary>
    /// 判读注册表 <c>Flags</c>（纯逻辑，可单测）。
    /// </summary>
    /// <remarks>
    /// **真机踩过（2026-12-10）**：`Flags` 是 <c>HCF_*</c> 位掩码，不是布尔 —— Windows 开启高对比度时
    /// 实际写的是 <b>127</b>（0x7F），早期实现只认 <c>== 1</c> → 真实高对比度下**根本不会**切到系统色。
    /// 正确判据是 bit0（<c>HCF_HIGHCONTRASTON</c>）。
    /// </remarks>
    /// <param name="flags">注册表值（读不到为 null）。</param>
    /// <returns>是否开启。</returns>
    public static bool IsHighContrastFlags(int? flags) => flags is { } value && (value & HcfHighContrastOn) != 0;

    private static int? ReadDword(string subKey, string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey);
            return ToInt(key?.GetValue(valueName));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// 注册表值 → int（纯逻辑，可单测）。
    /// </summary>
    /// <remarks>
    /// **真机踩过（2026-12-10）**：高对比度的 <c>Flags</c> 在这台机器上是**字符串</c>（<c>"127"</c>）而不是 DWORD，
    /// 旧实现只认 <c>int</c> → 永远判成「没开高对比度」。两种类型都要吃。
    /// </remarks>
    /// <param name="value">注册表原始值。</param>
    /// <returns>数值；不是数字或读不到时返回 null。</returns>
    public static int? ToInt(object? value) => value switch
    {
        int i => i,
        string s when int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };
}
