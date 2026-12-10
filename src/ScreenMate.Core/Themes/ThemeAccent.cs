namespace ScreenMate.Core.Themes;

/// <summary>
/// 一套强调色（由一个基色派生出的一组）。
/// </summary>
/// <param name="Base">填充基色（主按钮 / 选中勾选 / 开关轨道）。</param>
/// <param name="Hover">填充悬停态。</param>
/// <param name="Pressed">填充按下态。</param>
/// <param name="OnAccent">强调色填充之上的文字色（黑或白，按对比度选）。</param>
/// <param name="Subtle">强调色弱背景（基色淡抹在表面色上）。</param>
/// <param name="Foreground">强调色**文字 / 图标 / 焦点环**（在表面色上保证 ≥4.5:1）。</param>
/// <param name="ForegroundOnGlass">强调色文字在**副屏玻璃层**上（对最坏情况「玻璃压纯白壁纸」保证 ≥4.5:1）。</param>
public sealed record ThemeAccentSet(
    ThemeColor Base,
    ThemeColor Hover,
    ThemeColor Pressed,
    ThemeColor OnAccent,
    ThemeColor Subtle,
    ThemeColor Foreground,
    ThemeColor ForegroundOnGlass);

/// <summary>
/// 强调色的派生（纯逻辑，可单测）。
///
/// <para><b>为什么要有这一层</b>：系统强调色只有一个基色，界面却需要悬停态、按下态、
/// 「强调色之上的文字色」、弱背景、以及**在表面/玻璃上可读的强调色文字**。
/// 在 App 层现算这些值 = 逻辑散在 UI 里、没有回归网，
/// 而「白字还是黑字压在强调色上」这种判断错一次就是可读性事故。</para>
///
/// <para><b>与官方的关系</b>：Fluent 2 的默认品牌色有 16 档 ramp（<c>colorBrandBackground</c> /
/// <c>colorBrandBackgroundHover</c> …），但**用户的系统强调色是任意颜色、没有 ramp**。
/// 所以：默认值（<see cref="ThemeTokens.AccentLightDefault" /> / <see cref="ThemeTokens.AccentDarkDefault" />）
/// 直接取官方 ramp 档位；运行时拿到系统强调色后按**线性混合**派生（色域安全），并用对比度下限兜底
/// （规范见 <c>docs/design/40-fluent-design-standard.md</c> §2.4）。</para>
/// </summary>
public static class ThemeAccent
{
    /// <summary>弱背景的混合比例（基色 18% + 表面色 82%）。</summary>
    private const double SubtleAlpha = 0.18;

    /// <summary>悬停态的亮度增量。</summary>
    private const double HoverDelta = 0.08;

    /// <summary>按下态的亮度增量。</summary>
    private const double PressedDelta = 0.16;

    /// <summary>正文可读性下限（WCAG AA）。</summary>
    public const double TextContrastFloor = 4.5;

    /// <summary>每一步亮度调整的幅度。</summary>
    private const double Step = 0.02;

    /// <summary>最多调整多少步（够覆盖「系统强调色几乎和表面同色」这种极端情况）。</summary>
    private const int MaxSteps = 40;

    /// <summary>
    /// 从一个基色派生整套强调色。
    /// </summary>
    /// <param name="baseColor">基色（系统强调色或默认色）。</param>
    /// <param name="surface">弱背景与「强调色文字」要落在哪个表面色上。</param>
    /// <returns>强调色组。</returns>
    public static ThemeAccentSet Derive(ThemeColor baseColor, ThemeColor surface)
    {
        // 悬停 / 按下朝「远离表面」的方向走：深色表面上变亮、浅色表面上变暗
        // （官方也是这个方向：浅色 brand80 → hover brand70；深色 brand70 → hover brand80）。
        var surfaceIsDark = surface.RelativeLuminance() < 0.5;
        var direction = surfaceIsDark ? 1 : -1;
        var hover = Lighten(baseColor, direction * HoverDelta);
        var pressed = Lighten(baseColor, direction * PressedDelta);
        var onAccent = BestForeground(baseColor);
        var subtle = ThemeColor.CompositeOver(
            new ThemeColor(baseColor.R, baseColor.G, baseColor.B, (byte)Math.Round(SubtleAlpha * 255)),
            surface);

        // 强调色文字：表面是深色就往亮调，浅色就往暗调，直到 ≥4.5:1。
        var lightenOnSurface = surface.RelativeLuminance() < 0.5;
        var foreground = EnsureContrast(baseColor, surface, TextContrastFloor, lightenOnSurface);

        // 副屏玻璃层恒为深色 → 一律往亮调，且要对「玻璃压纯白壁纸」这个最坏情况达标。
        var foregroundOnGlass = EnsureContrast(baseColor, ThemeTokens.GlassOverWhite, TextContrastFloor, lighten: true);

        return new ThemeAccentSet(baseColor, hover, pressed, onAccent, subtle, foreground, foregroundOnGlass);
    }

    /// <summary>
    /// 把颜色朝某个方向调整亮度，直到它与背景的对比度达标。
    /// </summary>
    /// <param name="color">原色。</param>
    /// <param name="background">背景色。</param>
    /// <param name="floor">对比度下限。</param>
    /// <param name="lighten">true = 往亮调，false = 往暗调。</param>
    /// <returns>达标颜色；怎么调都不达标时返回对比度最高的那个。</returns>
    public static ThemeColor EnsureContrast(ThemeColor color, ThemeColor background, double floor, bool lighten)
    {
        if (ThemeColor.ContrastRatio(color, background) >= floor)
        {
            return color;
        }

        var best = color;
        var bestRatio = ThemeColor.ContrastRatio(color, background);

        for (var i = 1; i <= MaxSteps; i++)
        {
            var candidate = Lighten(color, (lighten ? 1 : -1) * Step * i);
            var ratio = ThemeColor.ContrastRatio(candidate, background);

            if (ratio > bestRatio)
            {
                best = candidate;
                bestRatio = ratio;
            }

            if (ratio >= floor)
            {
                return candidate;
            }
        }

        return best;
    }

    /// <summary>
    /// 朝白（正数）或朝黑（负数）按比例混合 —— **色域安全**的明暗调整。
    /// </summary>
    /// <param name="color">原色。</param>
    /// <param name="delta">比例（正数变亮、负数变暗；绝对值是「朝目标色走多远」）。</param>
    /// <returns>调整后的颜色（alpha 不变）。</returns>
    /// <remarks>
    /// 以前用 HSL 调亮度：高饱和色的某些档位会算出**超出 0..255 的通道**，
    /// 强转成 byte 直接回绕 → 颜色被悄悄改坏（实测 <c>#0F6CBD</c> 提亮 8% 会变成偏红的怪色）。
    /// 改成线性混合后永远在色域内，且亮度单调。
    /// </remarks>
    public static ThemeColor Lighten(ThemeColor color, double delta)
    {
        var target = delta >= 0 ? ThemeColor.White : ThemeColor.Black;
        var t = Math.Min(Math.Abs(delta), 1);

        static byte Mix(byte from, byte to, double amount)
            => (byte)Math.Round(from + (to - from) * amount);

        return new ThemeColor(
            Mix(color.R, target.R, t),
            Mix(color.G, target.G, t),
            Mix(color.B, target.B, t),
            color.A);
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
}
