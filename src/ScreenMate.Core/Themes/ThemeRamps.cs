using System.Globalization;

namespace ScreenMate.Core.Themes;

/// <summary>
/// 色阶（ramp）里的一档。命名与 Fluent 2 global token 一致（shade 越深越暗、tint 越浅越亮）。
/// </summary>
public enum ThemeRampVariant
{
    /// <summary>shade50（最深）。</summary>
    Shade50,

    /// <summary>shade40。</summary>
    Shade40,

    /// <summary>shade30。</summary>
    Shade30,

    /// <summary>shade20。</summary>
    Shade20,

    /// <summary>shade10。</summary>
    Shade10,

    /// <summary>primary（该色阶的基准色）。</summary>
    Primary,

    /// <summary>tint10。</summary>
    Tint10,

    /// <summary>tint20。</summary>
    Tint20,

    /// <summary>tint30。</summary>
    Tint30,

    /// <summary>tint40。</summary>
    Tint40,

    /// <summary>tint50。</summary>
    Tint50,

    /// <summary>tint60（最浅）。</summary>
    Tint60,
}

/// <summary>
/// Fluent 2 的 **global token**（色阶表）—— 本项目所有颜色取值的唯一合法来源。
///
/// <para><b>为什么要有这一层</b>：以前 <see cref="ThemeTokens" /> 里直接写十六进制，
/// 取值来自三套体系（v9 web alias / WinUI 主题资源 / Win10 时代状态色），
/// 一半不在官方 ramp 上 → 「看着像 Fluent，但拿官方表对不上」，后续开发只能继续拍脑袋。
/// 现在 token 表只允许写 <c>ThemeRamps.Grey(84)</c> / <c>ThemeRamps.Cranberry(ThemeRampVariant.Tint30)</c>
/// 这类引用，**十六进制只存在于本文件**，而本文件的值逐个抄自
/// <c>microsoft/fluentui</c> 的 <c>packages/tokens/src/global/colors.ts</c>（2026-12 核对）。</para>
///
/// <para>规范见 <c>docs/design/40-fluent-design-standard.md</c> §二。</para>
/// </summary>
public static class ThemeRamps
{
    /// <summary>不透明白（<c>Global.Color.White</c>）。</summary>
    public static ThemeColor White { get; } = ThemeColor.White;

    /// <summary>不透明黑（<c>Global.Color.Black</c>）。</summary>
    public static ThemeColor Black { get; } = ThemeColor.Black;

    // ---- 中性色阶（Global.Color.Grey.*，步长 2） -------------------------------

    private static readonly Dictionary<int, string> GreyHex = new()
    {
        [2] = "#050505",
        [4] = "#0a0a0a",
        [6] = "#0f0f0f",
        [8] = "#141414",
        [10] = "#1a1a1a",
        [12] = "#1f1f1f",
        [14] = "#242424",
        [16] = "#292929",
        [18] = "#2e2e2e",
        [20] = "#333333",
        [22] = "#383838",
        [24] = "#3d3d3d",
        [26] = "#424242",
        [28] = "#474747",
        [30] = "#4d4d4d",
        [32] = "#525252",
        [34] = "#575757",
        [36] = "#5c5c5c",
        [38] = "#616161",
        [40] = "#666666",
        [42] = "#6b6b6b",
        [44] = "#707070",
        [46] = "#757575",
        [48] = "#7a7a7a",
        [50] = "#808080",
        [52] = "#858585",
        [54] = "#8a8a8a",
        [56] = "#8f8f8f",
        [58] = "#949494",
        [60] = "#999999",
        [62] = "#9e9e9e",
        [64] = "#a3a3a3",
        [66] = "#a8a8a8",
        [68] = "#adadad",
        [70] = "#b3b3b3",
        [72] = "#b8b8b8",
        [74] = "#bdbdbd",
        [76] = "#c2c2c2",
        [78] = "#c7c7c7",
        [80] = "#cccccc",
        [82] = "#d1d1d1",
        [84] = "#d6d6d6",
        [86] = "#dbdbdb",
        [88] = "#e0e0e0",
        [90] = "#e6e6e6",
        [92] = "#ebebeb",
        [94] = "#f0f0f0",
        [96] = "#f5f5f5",
        [98] = "#fafafa",
        [99] = "#fcfcfc",
    };

    /// <summary>取中性色阶的一档（<c>Global.Color.Grey.{step}</c>）。</summary>
    /// <param name="step">档位（2..99 的偶数，外加 99）。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Grey(int step)
        => GreyHex.TryGetValue(step, out var hex)
            ? ThemeColor.Parse(hex)
            : throw new ArgumentOutOfRangeException(nameof(step), step, "中性色阶没有这一档");

    // ---- 透明叠层（Global.Color.WhiteAlpha / BlackAlpha / Grey{10,12,14}Alpha） ----

    private static readonly int[] AlphaSteps = [5, 10, 20, 30, 40, 50, 60, 70, 80, 90];

    /// <summary>白色透明叠层（<c>Global.Color.WhiteAlpha.{percent}</c>）。</summary>
    /// <param name="percent">不透明度百分比（5/10/20/…/90）。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor WhiteAlpha(int percent) => Alpha(255, 255, 255, percent);

    /// <summary>黑色透明叠层（<c>Global.Color.BlackAlpha.{percent}</c>）。</summary>
    /// <param name="percent">不透明度百分比（5/10/20/…/90）。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor BlackAlpha(int percent) => Alpha(0, 0, 0, percent);

    /// <summary>中性灰透明叠层（<c>Global.Color.Grey{10|12|14}Alpha.{percent}</c>）。</summary>
    /// <param name="greyStep">底色档位（只支持 10 / 12 / 14，与官方一致）。</param>
    /// <param name="percent">不透明度百分比。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor GreyAlpha(int greyStep, int percent)
    {
        var baseColor = Grey(greyStep);
        return Alpha(baseColor.R, baseColor.G, baseColor.B, percent);
    }

    private static ThemeColor Alpha(byte r, byte g, byte b, int percent)
    {
        if (!AlphaSteps.Contains(percent))
        {
            throw new ArgumentOutOfRangeException(nameof(percent), percent, "透明叠层只支持 5/10/20/30/40/50/60/70/80/90");
        }

        return new ThemeColor(r, g, b, (byte)Math.Round(percent / 100d * 255));
    }

    // ---- 品牌色阶（Global.Color.Brand.*，步长 10） -----------------------------

    private static readonly Dictionary<int, string> BrandHex = new()
    {
        [10] = "#001526",
        [20] = "#002848",
        [30] = "#043862",
        [40] = "#004578",
        [50] = "#004c87",
        [60] = "#005a9e",
        [70] = "#106ebe",
        [80] = "#0078d4",
        [90] = "#1890f1",
        [100] = "#2899f5",
        [110] = "#3aa0f3",
        [120] = "#6cb8f6",
        [130] = "#82c7ff",
        [140] = "#c7e0f4",
        [150] = "#deecf9",
        [160] = "#eff6fc",
    };

    /// <summary>取品牌色阶的一档（<c>Global.Color.Brand.{step}</c>）。</summary>
    /// <param name="step">档位（10..160，步长 10）。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Brand(int step)
        => BrandHex.TryGetValue(step, out var hex)
            ? ThemeColor.Parse(hex)
            : throw new ArgumentOutOfRangeException(nameof(step), step, "品牌色阶没有这一档");

    // ---- 状态色与数据色阶（Global.Color.{Cranberry,Green,Orange,Blue,…}） --------

    private static readonly Dictionary<string, string[]> RampHex = new(StringComparer.Ordinal)
    {
        ["cranberry"] = ["#200205", "#3b0509", "#6e0811", "#960b18", "#b10e1c", "#c50f1f", "#cc2635", "#d33f4c", "#dc626d", "#eeacb2", "#f6d1d5", "#fdf3f4"],
        ["green"] = ["#031403", "#052505", "#094509", "#0c5e0c", "#0e700e", "#107c10", "#218c21", "#359b35", "#54b054", "#9fd89f", "#c9eac9", "#f1faf1"],
        ["orange"] = ["#271002", "#4a1e04", "#8a3707", "#bc4b09", "#de590b", "#f7630c", "#f87528", "#f98845", "#faa06b", "#fdcfb4", "#fee5d7", "#fff9f5"],
        ["blue"] = ["#001322", "#002440", "#004377", "#005ba1", "#006cbf", "#0078d4", "#1a86d9", "#3595de", "#5caae5", "#a9d3f2", "#d0e7f8", "#f3f9fd"],
        ["lightBlue"] = ["#091823", "#112d42", "#20547c", "#2c72a8", "#3487c7", "#3a96dd", "#4fa1e1", "#65ade5", "#83bdeb", "#bfddf5", "#dcedfa", "#f6fafe"],
        ["marigold"] = ["#251a00", "#463100", "#835b00", "#b27c00", "#d39300", "#eaa300", "#edad1c", "#efb839", "#f2c661", "#f9e2ae", "#fcefd3", "#fefbf4"],
        ["seafoam"] = ["#002111", "#003d20", "#00723b", "#009b51", "#00b85f", "#00cc6a", "#19d279", "#34d889", "#5ae0a0", "#a8f0cd", "#cff7e4", "#f3fdf8"],
        ["red"] = ["#210809", "#3f1011", "#751d1f", "#9f282b", "#bc2f32", "#d13438", "#d7494c", "#dc5e62", "#e37d80", "#f1bbbc", "#f8dadb", "#fdf6f6"],
    };

    private static readonly ThemeRampVariant[] VariantOrder =
    [
        ThemeRampVariant.Shade50, ThemeRampVariant.Shade40, ThemeRampVariant.Shade30, ThemeRampVariant.Shade20,
        ThemeRampVariant.Shade10, ThemeRampVariant.Primary, ThemeRampVariant.Tint10, ThemeRampVariant.Tint20,
        ThemeRampVariant.Tint30, ThemeRampVariant.Tint40, ThemeRampVariant.Tint50, ThemeRampVariant.Tint60,
    ];

    /// <summary>已登记的色阶名（状态色 + 数据色板）。</summary>
    public static IReadOnlyCollection<string> RampNames => RampHex.Keys;

    /// <summary>取某个色阶的一档（如 <c>Cranberry(Tint30)</c> = <c>Global.Color.Cranberry.Tint30</c>）。</summary>
    /// <param name="ramp">色阶名（小驼峰，如 <c>cranberry</c> / <c>lightBlue</c>）。</param>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Ramp(string ramp, ThemeRampVariant variant)
    {
        if (!RampHex.TryGetValue(ramp, out var hexes))
        {
            throw new ArgumentOutOfRangeException(nameof(ramp), ramp, "没有登记这个色阶");
        }

        var index = Array.IndexOf(VariantOrder, variant);
        return ThemeColor.Parse(hexes[index]);
    }

    /// <summary> cranberry（危险状态色阶）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Cranberry(ThemeRampVariant variant) => Ramp("cranberry", variant);

    /// <summary>green（成功状态色阶）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Green(ThemeRampVariant variant) => Ramp("green", variant);

    /// <summary>orange（警告状态色阶）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Orange(ThemeRampVariant variant) => Ramp("orange", variant);

    /// <summary>blue（数据色板）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Blue(ThemeRampVariant variant) => Ramp("blue", variant);

    /// <summary>lightBlue（数据色板）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor LightBlue(ThemeRampVariant variant) => Ramp("lightBlue", variant);

    /// <summary>marigold（数据色板）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Marigold(ThemeRampVariant variant) => Ramp("marigold", variant);

    /// <summary>seafoam（数据色板）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Seafoam(ThemeRampVariant variant) => Ramp("seafoam", variant);

    /// <summary>red（数据色板）。</summary>
    /// <param name="variant">档位。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Red(ThemeRampVariant variant) => Ramp("red", variant);

    /// <summary>
    /// 本文件登记的**全部**颜色（给门禁用：token 表里的取值必须落在这张表里，
    /// 或者是 <see cref="ThemeTokens.Extensions" /> 里逐条登记过的扩展值）。
    /// </summary>
    public static IReadOnlyCollection<ThemeColor> All { get; } = BuildAll();

    private static IReadOnlyCollection<ThemeColor> BuildAll()
    {
        var all = new List<ThemeColor> { White, Black };

        foreach (var hex in GreyHex.Values)
        {
            all.Add(ThemeColor.Parse(hex));
        }

        foreach (var hex in BrandHex.Values)
        {
            all.Add(ThemeColor.Parse(hex));
        }

        foreach (var hexes in RampHex.Values)
        {
            foreach (var hex in hexes)
            {
                all.Add(ThemeColor.Parse(hex));
            }
        }

        foreach (var step in AlphaSteps)
        {
            all.Add(WhiteAlpha(step));
            all.Add(BlackAlpha(step));
            foreach (var grey in new[] { 10, 12, 14 })
            {
                all.Add(GreyAlpha(grey, step));
            }
        }

        return all;
    }

    /// <summary>色阶名的展示用写法（给生成器写注释用）。</summary>
    /// <param name="ramp">色阶名。</param>
    /// <param name="variant">档位。</param>
    /// <returns>如 <c>Global.Color.Cranberry.Tint30</c>。</returns>
    public static string Describe(string ramp, ThemeRampVariant variant)
    {
        var name = char.ToUpperInvariant(ramp[0]) + ramp[1..];
        return string.Create(CultureInfo.InvariantCulture, $"Global.Color.{name}.{variant}");
    }
}
