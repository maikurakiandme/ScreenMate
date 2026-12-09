using Microsoft.Win32;

namespace ScreenMate.Core.Themes;

/// <summary>
/// 读系统的深浅色与强调色（注册表，无 UI 依赖）。
///
/// <para><b>为什么读注册表而不是用 API</b>：
/// ① 系统的「应用深浅色」在 <c>HKCU\...\Themes\Personalize\AppsUseLightTheme</c>（DWORD，1 = 浅色）；
/// ② 强调色在 <c>HKCU\...\Explorer\Accent\AccentPalette</c>（二进制调色板，见 <see cref="ThemeAccentPalette" />）；
/// ③ 高对比度在 <c>HKCU\Control Panel\Accessibility\HighContrast\Flags</c>（DWORD，1 = 开启）。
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

    /// <summary>
    /// 系统是不是开启了高对比度。
    /// </summary>
    /// <remarks>高对比度下应该尊重系统配色，不要注入自己的强调色与表面色。</remarks>
    /// <returns>是不是高对比度。</returns>
    public static bool IsHighContrast()
    {
        var value = ReadDword(HighContrastKey, "Flags");
        return value is 1;
    }

    private static int? ReadDword(string subKey, string valueName)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(subKey);
            var value = key?.GetValue(valueName);
            return value is int i ? i : null;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
