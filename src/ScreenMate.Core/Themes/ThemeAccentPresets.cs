namespace ScreenMate.Core.Themes;

/// <summary>一个可选的预设强调色（显示名 + 颜色）。</summary>
/// <param name="Name">显示名。</param>
/// <param name="Color">颜色。</param>
public sealed record ThemeAccentPreset(string Name, ThemeColor Color);

/// <summary>
/// 预设强调色色板（设置 → 外观里的色块，2026-12-12）。
///
/// <para><b>取值全部引用官方色阶表</b>（<see cref="ThemeRamps" />，docs/design/40 §2 的硬线：
/// 颜色取值只能引用 ThemeRamps）—— 每个预设取对应色阶的 <c>Primary</c> 档，
/// 就是 Windows「个性化 → 颜色」里那批经典强调色的同源色。</para>
/// </summary>
public static class ThemeAccentPresets
{
    /// <summary>预设色板（顺序 = 界面上色块的顺序）。</summary>
    public static IReadOnlyList<ThemeAccentPreset> All { get; } =
    [
        new("蓝", ThemeRamps.Blue(ThemeRampVariant.Primary)),
        new("浅蓝", ThemeRamps.LightBlue(ThemeRampVariant.Primary)),
        new("青绿", ThemeRamps.Seafoam(ThemeRampVariant.Primary)),
        new("绿", ThemeRamps.Green(ThemeRampVariant.Primary)),
        new("金黄", ThemeRamps.Marigold(ThemeRampVariant.Primary)),
        new("橙", ThemeRamps.Orange(ThemeRampVariant.Primary)),
        new("红", ThemeRamps.Red(ThemeRampVariant.Primary)),
        new("洋红", ThemeRamps.Cranberry(ThemeRampVariant.Primary)),
    ];
}
