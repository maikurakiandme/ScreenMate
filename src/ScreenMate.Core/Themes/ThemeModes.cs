namespace ScreenMate.Core.Themes;

/// <summary>主题模式（用户可选）。</summary>
public enum ThemeMode
{
    /// <summary>跟随系统（默认）。</summary>
    Auto,

    /// <summary>强制浅色。</summary>
    Light,

    /// <summary>强制深色。</summary>
    Dark,
}

/// <summary>
/// 主题模式的解析与解析（纯逻辑，无 Win32 依赖 → 可单测）。
/// </summary>
public static class ThemeModes
{
    /// <summary>设置文件里的字面量：跟随系统。</summary>
    public const string AutoValue = "auto";

    /// <summary>设置文件里的字面量：浅色。</summary>
    public const string LightValue = "light";

    /// <summary>设置文件里的字面量：深色。</summary>
    public const string DarkValue = "dark";

    /// <summary>
    /// 解析设置文件里的字面量。**未知值一律当「跟随系统」**——
    /// 设置文件是用户可编辑的（还可能被旧版本写坏），不能因为一个字符串解析失败就让应用起不来。
    /// </summary>
    /// <param name="value">字面量。</param>
    /// <returns>主题模式。</returns>
    public static ThemeMode Parse(string? value)
    {
        var normalized = (value ?? string.Empty).Trim().ToLowerInvariant();
        return normalized switch
        {
            LightValue => ThemeMode.Light,
            DarkValue => ThemeMode.Dark,
            _ => ThemeMode.Auto,
        };
    }

    /// <summary>主题模式 → 设置文件里的字面量。</summary>
    /// <param name="mode">主题模式。</param>
    /// <returns>字面量。</returns>
    public static string ToValue(ThemeMode mode) => mode switch
    {
        ThemeMode.Light => LightValue,
        ThemeMode.Dark => DarkValue,
        _ => AutoValue,
    };

    /// <summary>
    /// 解析出**实际生效**的变体。
    /// </summary>
    /// <param name="mode">用户选择的模式。</param>
    /// <param name="systemIsLight">系统当前是不是浅色。</param>
    /// <returns>生效的变体。</returns>
    public static ThemeVariant Resolve(ThemeMode mode, bool systemIsLight) => mode switch
    {
        ThemeMode.Light => ThemeVariant.Light,
        ThemeMode.Dark => ThemeVariant.Dark,
        _ => systemIsLight ? ThemeVariant.Light : ThemeVariant.Dark,
    };
}
