namespace ScreenMate.Core.Themes;

/// <summary>强调色模式（用户可选）。</summary>
public enum AccentMode
{
    /// <summary>跟随系统（默认；Windows「个性化 → 颜色」）。</summary>
    System,

    /// <summary>自定义颜色（预设色块或用户输入的颜色值）。</summary>
    Custom,
}

/// <summary>
/// 强调色模式的解析与生效值求解（纯逻辑，无 Win32 依赖 → 可单测）。
///
/// <para><b>为什么要有这一层</b>（2026-12-12 用户要求）：设置里原来只有一句
/// 「强调色跟着系统」的说明文字 —— 显示信息却不能选，等于没有这个设置。
/// 现在改成「跟随系统 / 自定义」，自定义可以挑预设色块或输入任意颜色值。</para>
///
/// <para>解析语义与 <see cref="ThemeModes" /> 一致：<b>未知值一律当「跟随系统」</b>——
/// 设置文件是用户可编辑的，不能因为一个字符串写坏就让应用起不来。</para>
/// </summary>
public static class AccentModes
{
    /// <summary>设置文件里的字面量：跟随系统。</summary>
    public const string SystemValue = "system";

    /// <summary>设置文件里的字面量：自定义。</summary>
    public const string CustomValue = "custom";

    /// <summary>解析设置文件里的字面量。未知值一律当「跟随系统」。</summary>
    /// <param name="value">字面量。</param>
    /// <returns>强调色模式。</returns>
    public static AccentMode Parse(string? value)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            CustomValue => AccentMode.Custom,
            _ => AccentMode.System,
        };
    }

    /// <summary>强调色模式 → 设置文件里的字面量。</summary>
    /// <param name="mode">强调色模式。</param>
    /// <returns>字面量。</returns>
    public static string ToValue(AccentMode mode) => mode switch
    {
        AccentMode.Custom => CustomValue,
        _ => SystemValue,
    };

    /// <summary>
    /// 求**生效的自定义基色**：自定义模式 + 合法颜色值才有值；
    /// 其余（跟随系统 / 颜色值写坏）一律 null = 回到系统强调色。
    /// </summary>
    /// <param name="mode">强调色模式。</param>
    /// <param name="customColor">自定义颜色值（如 <c>#0078D4</c>）。</param>
    /// <returns>自定义基色；跟随系统或解析失败返回 null。</returns>
    public static ThemeColor? Resolve(AccentMode mode, string? customColor)
    {
        if (mode != AccentMode.Custom)
        {
            return null;
        }

        return ResolveCustom(customColor);
    }

    /// <summary>
    /// 解析用户输入的颜色值（<c>#RRGGBB</c> / <c>#RGB</c> / <c>rgb(…)</c>）；非法返回 null。
    /// 手输的六位 / 三位十六进制不带 <c>#</c> 也认（用户不该被迫记住要写井号）。
    /// </summary>
    /// <param name="customColor">颜色文本。</param>
    /// <returns>颜色；解析失败返回 null。</returns>
    public static ThemeColor? ResolveCustom(string? customColor)
    {
        var text = (customColor ?? string.Empty).Trim();
        if (text.Length == 0)
        {
            return null;
        }

        if (!text.StartsWith('#') && (text.Length == 6 || text.Length == 3) && IsHex(text))
        {
            text = "#" + text;
        }

        return ThemeColor.TryParse(text, out var color) ? color : null;
    }

    private static bool IsHex(string text)
    {
        foreach (var c in text)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>格式化成设置文件 / 界面显示用的 <c>#RRGGBB</c>。</summary>
    /// <param name="color">颜色。</param>
    /// <returns>十六进制文本。</returns>
    public static string ToHex(ThemeColor color) => color.ToHexRgb();
}
