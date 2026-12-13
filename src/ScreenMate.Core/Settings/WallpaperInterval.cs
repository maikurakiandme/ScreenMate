namespace ScreenMate.Core.Settings;

/// <summary>自定义轮播间隔的单位。</summary>
public enum WallpaperIntervalUnit
{
    /// <summary>秒。</summary>
    Seconds,

    /// <summary>分钟。</summary>
    Minutes,

    /// <summary>小时。</summary>
    Hours,
}

/// <summary>
/// 壁纸轮播间隔的<strong>预设与自定义换算</strong>（纯逻辑，有单测）。
///
/// <para>存储仍是秒（<c>AppSettings.WallpaperIntervalSeconds</c>，不改 settings schema）；
/// 界面上按「常见间隔 + 自定义」呈现 —— 预设跨秒 / 分钟 / 小时三档，自定义填数字 + 选单位。</para>
///
/// <para>范围 5 秒 ~ 24 小时：下限防手抖填 0 把轮播打成空转，上限防填出「比会话还长」的间隔
/// （超出范围一律夹到边界，并给错误文案让界面提示）。</para>
/// </summary>
public static class WallpaperInterval
{
    /// <summary>最短间隔（秒）。</summary>
    public const int MinSeconds = 5;

    /// <summary>最长间隔（秒，24 小时）。</summary>
    public const int MaxSeconds = 24 * 60 * 60;

    /// <summary>界面下拉里的「自定义…」项文本。</summary>
    public const string CustomLabel = "自定义…";

    /// <summary>常见预设（显示文案，秒）。只留常用的 5 档（2026-12-13 用户要求删减）：
    /// 秒级太快、3 小时又不像轮播，其余走「自定义…」。</summary>
    public static readonly IReadOnlyList<(string Label, int Seconds)> Presets =
    [
        ("1 分钟", 60),
        ("5 分钟", 5 * 60),
        ("10 分钟", 10 * 60),
        ("30 分钟", 30 * 60),
        ("1 小时", 60 * 60),
    ];

    /// <summary>某秒数是否正好命中预设。</summary>
    public static bool IsPreset(int seconds) => Presets.Any(p => p.Seconds == seconds);

    /// <summary>
    /// 秒 → 人话（<c>5400</c> →「1 小时 30 分钟」）：只列非零单位，
    /// 预设值返回与预设一致的文案。
    /// </summary>
    public static string Format(int seconds)
    {
        seconds = Math.Clamp(seconds, MinSeconds, MaxSeconds);
        foreach (var (label, preset) in Presets)
        {
            if (preset == seconds)
            {
                return label;
            }
        }

        var hours = seconds / 3600;
        var minutes = (seconds % 3600) / 60;
        var rest = seconds % 60;

        var parts = new List<string>(3);
        if (hours > 0)
        {
            parts.Add($"{hours} 小时");
        }

        if (minutes > 0)
        {
            parts.Add($"{minutes} 分钟");
        }

        if (rest > 0 || parts.Count == 0)
        {
            parts.Add($"{rest} 秒");
        }

        return string.Join(" ", parts);
    }

    /// <summary>
    /// 自定义输入（数值文本 + 单位）→ 秒。
    /// </summary>
    /// <param name="valueText">用户填的数字（正整数）。</param>
    /// <param name="unit">单位。</param>
    /// <param name="seconds">换算出的秒（保证落在范围内；解析失败时是 <see cref="MinSeconds" />）。</param>
    /// <param name="error">错误 / 调整说明（null = 没问题；界面拿它做提示）。</param>
    /// <returns>输入是否有效（false = 文字不是正整数）。</returns>
    public static bool FromCustom(string? valueText, WallpaperIntervalUnit unit, out int seconds, out string? error)
    {
        seconds = MinSeconds;
        if (!int.TryParse(valueText?.Trim(), out var value) || value <= 0)
        {
            error = "请输入一个正整数。";
            return false;
        }

        var scaled = unit switch
        {
            WallpaperIntervalUnit.Minutes => value * 60,
            WallpaperIntervalUnit.Hours => value * 3600,
            _ => value,
        };

        // long 级别再夹，防「小时」填大数溢出 int。
        var clamped = (int)Math.Clamp((long)scaled, MinSeconds, MaxSeconds);
        seconds = clamped;
        error = clamped == scaled
            ? null
            : $"超出范围，已按 {Format(clamped)} 算（范围 {Format(MinSeconds)} ~ {Format(MaxSeconds)}）。";
        return true;
    }

    /// <summary>
    /// 秒 → 自定义输入的种子（选能整除的最大单位：<c>5400</c> → 1.5 不行，退到 90 分钟）。
    /// </summary>
    public static (int Value, WallpaperIntervalUnit Unit) BestUnit(int seconds)
    {
        seconds = Math.Clamp(seconds, MinSeconds, MaxSeconds);
        if (seconds % 3600 == 0)
        {
            return (seconds / 3600, WallpaperIntervalUnit.Hours);
        }

        if (seconds % 60 == 0)
        {
            return (seconds / 60, WallpaperIntervalUnit.Minutes);
        }

        return (seconds, WallpaperIntervalUnit.Seconds);
    }
}
