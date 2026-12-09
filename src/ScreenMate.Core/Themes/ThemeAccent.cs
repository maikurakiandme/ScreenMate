namespace ScreenMate.Core.Themes;

/// <summary>
/// 一套强调色（由一个基色派生出的一组）。
/// </summary>
/// <param name="Base">基色。</param>
/// <param name="Hover">悬停态（比基色亮一点）。</param>
/// <param name="Pressed">按下态（比基色亮两点）。</param>
/// <param name="OnAccent">强调色之上的文字色（黑或白，按对比度选）。</param>
/// <param name="Subtle">强调色弱背景（基色 18% 叠在表面色上）。</param>
public sealed record ThemeAccentSet(
    ThemeColor Base,
    ThemeColor Hover,
    ThemeColor Pressed,
    ThemeColor OnAccent,
    ThemeColor Subtle);

/// <summary>
/// 强调色的派生（纯逻辑，可单测）。
///
/// <para>为什么要有这一层：系统强调色只有一个基色，界面却需要悬停态、按下态、
/// 「强调色之上的文字色」、弱背景。**在 App 层现算这些值 = 逻辑散在 UI 里、没有回归网**，
/// 而「白字还是黑字压在强调色上」这种判断错一次就是可读性事故。</para>
/// </summary>
public static class ThemeAccent
{
    /// <summary>弱背景的混合比例（基色 18% + 表面色 82%）。</summary>
    private const double SubtleAlpha = 0.18;

    /// <summary>悬停态的亮度增量。</summary>
    private const double HoverDelta = 0.08;

    /// <summary>按下态的亮度增量。</summary>
    private const double PressedDelta = 0.16;

    /// <summary>
    /// 从一个基色派生整套强调色。
    /// </summary>
    /// <param name="baseColor">基色。</param>
    /// <param name="surface">弱背景要叠在哪个表面色上。</param>
    /// <returns>强调色组。</returns>
    public static ThemeAccentSet Derive(ThemeColor baseColor, ThemeColor surface)
    {
        var hover = Lighten(baseColor, HoverDelta);
        var pressed = Lighten(baseColor, PressedDelta);
        var onAccent = BestForeground(baseColor);
        var subtle = ThemeColor.CompositeOver(new ThemeColor(baseColor.R, baseColor.G, baseColor.B, (byte)Math.Round(SubtleAlpha * 255)), surface);

        return new ThemeAccentSet(baseColor, hover, pressed, onAccent, subtle);
    }

    /// <summary>
    /// 按 HSL 亮度调整颜色（保持色相与饱和度）。
    /// </summary>
    /// <param name="color">原色。</param>
    /// <param name="delta">亮度增量（正数变亮，负数变暗）。</param>
    /// <returns>调整后的颜色。</returns>
    public static ThemeColor Lighten(ThemeColor color, double delta)
    {
        var (h, s, l) = ToHsl(color);
        var newL = Math.Clamp(l + delta, 0, 1);
        return FromHsl(h, s, newL, color.A);
    }

    /// <summary>
    /// 在黑与白之间选一个压在背景上更可读的颜色（WCAG 对比度更高者）。
    /// </summary>
    /// <param name="background">背景色。</param>
    /// <returns>文字色。</returns>
    public static ThemeColor BestForeground(ThemeColor background)
    {
        var withWhite = ThemeColor.ContrastRatio(ThemeColor.White, background);
        var withBlack = ThemeColor.ContrastRatio(ThemeColor.Black, background);
        return withWhite >= withBlack ? ThemeColor.White : ThemeColor.Black;
    }

    private static (double H, double S, double L) ToHsl(ThemeColor color)
    {
        var r = color.R / 255d;
        var g = color.G / 255d;
        var b = color.B / 255d;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2d;

        if (max == min)
        {
            return (0, 0, l);
        }

        var delta = max - min;
        var s = l > 0.5 ? delta / (2 - max - min) : delta / (max + min);

        double h;
        if (max == r)
        {
            h = (g - b) / delta + (g < b ? 6 : 0);
        }
        else if (max == g)
        {
            h = (b - r) / delta + 2;
        }
        else
        {
            h = (r - g) / delta + 4;
        }

        return (h / 6d, s, l);
    }

    private static ThemeColor FromHsl(double h, double s, double l, byte alpha)
    {
        if (s == 0)
        {
            var gray = (byte)Math.Round(l * 255);
            return new ThemeColor(gray, gray, gray, alpha);
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - l * s;
        var p = 2 * l - q;

        static double HueToRgb(double p, double q, double t)
        {
            if (t < 0)
            {
                t += 1;
            }

            if (t > 1)
            {
                t -= 1;
            }

            if (t < 1d / 6)
            {
                return p + (q - p) * 6 * t;
            }

            if (t < 1d / 2)
            {
                return q;
            }

            if (t < 2d / 3)
            {
                return p + (q - p) * (2d / 3 - t) * 6;
            }

            return p;
        }

        var r = HueToRgb(p, q, h + 1d / 3);
        var g = HueToRgb(p, q, h);
        var b = HueToRgb(p, q, h - 1d / 3);

        return new ThemeColor(
            (byte)Math.Round(r * 255),
            (byte)Math.Round(g * 255),
            (byte)Math.Round(b * 255),
            alpha);
    }
}
