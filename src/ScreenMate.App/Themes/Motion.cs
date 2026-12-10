using System.Windows;
using System.Windows.Markup;
using System.Windows.Media.Animation;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Themes;

/// <summary>
/// WPF 侧动效的取值来源（规范：docs/design/40 §八）。
///
/// <para><b>为什么不用生成的资源</b>：Storyboard 不是 DependencyObject，
/// 它的 <c>Duration</c> / <c>EasingFunction</c> 用不了 <c>DynamicResource</c>；
/// 而「减少动态效果」是**运行时**开关。所以走标记扩展：XAML 解析时向这里取值，
/// 取到的时长来自 token 表（官方档位），系统关掉动画时返回 0（等于不做动画）。</para>
///
/// <para><b>时长 / 曲线的 token 名由单测把关</b>（<c>ThemeArtifactTests</c> 扫 XAML），
/// 写错 token 名会在测试里红，而不是等到设置窗口打不开。</para>
/// </summary>
public static class Motion
{
    /// <summary>系统是否允许界面动画（控制面板「减少动态效果」）。</summary>
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    /// <summary>悬停 / 按下 / 焦点反馈（官方 <c>durationFaster</c> = 100ms）。</summary>
    public static Duration Hover => DurationOf("DurationFaster");

    /// <summary>对话框进场（官方 <c>durationGentle</c> = 250ms）。</summary>
    public static Duration Dialog => DurationOf("DurationGentle");

    /// <summary>页面切换（官方 <c>durationSlow</c> = 300ms）。</summary>
    public static Duration Page => DurationOf("DurationSlow");

    /// <summary>
    /// 给元素一个淡入（0 → 1）。系统关闭动画或时长为 0 时什么也不做。
    /// </summary>
    /// <param name="element">目标元素。</param>
    /// <param name="duration">时长。</param>
    public static void FadeIn(UIElement element, Duration duration)
    {
        if (!Enabled || duration.TimeSpan <= TimeSpan.Zero)
        {
            return;
        }

        // FillBehavior.Stop：播完回到基础值（1），不占着 Opacity 不放。
        var animation = new DoubleAnimation(0, 1, duration)
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = EasingOf("EasingStandard"),
        };

        element.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    /// <summary>取某个时长 token（毫秒）；系统关闭动画时返回 0。</summary>
    /// <param name="tokenName">时长 token 名（如 <c>DurationFaster</c>）。</param>
    /// <returns>WPF 时长。</returns>
    public static Duration DurationOf(string tokenName)
    {
        var token = ThemeTokens.Numbers.FirstOrDefault(n => string.Equals(n.Name, tokenName, StringComparison.Ordinal))
            ?? throw new ArgumentException($"没有这个时长 token：{tokenName}", nameof(tokenName));

        if (string.Equals(token.Unit, "ms", StringComparison.Ordinal))
        {
            return Enabled
                ? new Duration(TimeSpan.FromMilliseconds(token.Value))
                : new Duration(TimeSpan.Zero);
        }

        throw new ArgumentException($"token {tokenName} 的单位不是毫秒（{token.Unit}）", nameof(tokenName));
    }

    /// <summary>取某个缓动 token，包装成 WPF 的 <see cref="KeySplineEase" />。</summary>
    /// <param name="tokenName">缓动 token 名（如 <c>EasingStandard</c>）。</param>
    /// <returns>缓动函数。</returns>
    public static EasingFunctionBase EasingOf(string tokenName)
    {
        var token = ThemeTokens.Texts.FirstOrDefault(t => string.Equals(t.Name, tokenName, StringComparison.Ordinal))
            ?? throw new ArgumentException($"没有这个缓动 token：{tokenName}", nameof(tokenName));

        if (!ThemeEasing.TryParseKeySpline(token.Value, out var curve))
        {
            throw new ArgumentException($"token {tokenName} 不是可用的 cubic-bezier：{token.Value}", nameof(tokenName));
        }

        return new KeySplineEase(new KeySpline(curve.X1, curve.Y1, curve.X2, curve.Y2));
    }
}

/// <summary>
/// 按官方 <c>cubic-bezier</c> 曲线缓动。
///
/// <para><b>为什么自己写</b>：WPF 的 <c>EasingFunctionBase</c> 家族里**没有 <c>SplineEase</c>**
/// （只有 Back / Bounce / Circle / Cubic / Elastic / Exponential / Power / Quadratic / Quartic / Quintic / Sine），
/// 官方曲线只能拿 <see cref="KeySpline" /> 自己实现。</para>
/// </summary>
public sealed class KeySplineEase : EasingFunctionBase
{
    /// <summary>建一个默认曲线（官方 <c>curveEasyEase</c>）的实例。</summary>
    public KeySplineEase()
    {
    }

    /// <summary>建一个指定曲线的实例。</summary>
    /// <param name="keySpline">曲线。</param>
    public KeySplineEase(KeySpline keySpline) => KeySpline = keySpline;

    /// <summary>曲线。</summary>
    public KeySpline KeySpline { get; set; } = new(0.33, 0, 0.67, 1);

    /// <inheritdoc />
    protected override double EaseInCore(double normalizedTime)
        => KeySpline is null ? normalizedTime : KeySpline.GetSplineProgress(normalizedTime);

    /// <inheritdoc />
    protected override Freezable CreateInstanceCore() => new KeySplineEase();
}

/// <summary>
/// 时长标记扩展：<c>Duration="{themes:MotionDuration Token=DurationFaster}"</c>。
/// </summary>
[MarkupExtensionReturnType(typeof(Duration))]
public sealed class MotionDurationExtension : MarkupExtension
{
    /// <summary>时长 token 名。</summary>
    public string Token { get; set; } = "DurationFaster";

    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider) => Motion.DurationOf(Token);
}

/// <summary>
/// 缓动标记扩展：<c>EasingFunction="{themes:MotionEasing Token=EasingStandard}"</c>。
/// </summary>
[MarkupExtensionReturnType(typeof(EasingFunctionBase))]
public sealed class MotionEasingExtension : MarkupExtension
{
    /// <summary>缓动 token 名。</summary>
    public string Token { get; set; } = "EasingStandard";

    /// <inheritdoc />
    public override object ProvideValue(IServiceProvider serviceProvider) => Motion.EasingOf(Token);
}
