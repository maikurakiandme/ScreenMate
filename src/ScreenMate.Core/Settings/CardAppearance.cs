using System.Globalization;
using ScreenMate.Core.Themes;

namespace ScreenMate.Core.Settings;

/// <summary>副屏卡片的全局外观（归一化后的生效值）。</summary>
/// <param name="OpacityPercent">底版不透明度（百分比，0–100；0 = 完全透明）。</param>
/// <param name="BlurPx">背景模糊半径（px，0–60；0 = 关闭）。</param>
/// <param name="Border">是否显示卡片外框线。</param>
/// <param name="SmartColor">是否启用智能卡片底色（从当前壁纸取色，docs/design/45）。</param>
public readonly record struct CardAppearanceValues(int OpacityPercent, int BlurPx, bool Border, bool SmartColor);

/// <summary>
/// 副屏卡片全局外观的取值约束与派生（纯逻辑，有单测；docs/design/40 §2.5）。
///
/// <para>设置页只负责读控件 / 回填控件；钳制、旧设置兼容、填充色拼接都在这里。</para>
/// </summary>
public static class CardAppearance
{
    /// <summary>不透明度下限（0 = 完全透明；低不透明度由文字适配 / 文字阴影兜底，docs/design/45）。</summary>
    public const int MinOpacityPercent = 0;

    /// <summary>不透明度上限。</summary>
    public const int MaxOpacityPercent = 100;

    /// <summary>默认不透明度（默认仪表盘观感：留出壁纸通透感；对比度由智能底色 / 文字阴影兜底，docs/design/47）。</summary>
    public const int DefaultOpacityPercent = 76;

    /// <summary>模糊半径下限（0 = 关闭）。</summary>
    public const int MinBlurPx = 0;

    /// <summary>模糊半径上限。</summary>
    public const int MaxBlurPx = 60;

    /// <summary>默认模糊半径（与官方 token GlassBlur 的 30px 对齐）。</summary>
    public const int DefaultBlurPx = 30;

    /// <summary>默认显示卡片外框线（无壁纸 / 亮壁纸时给卡片一圈发丝线）。</summary>
    public const bool DefaultBorder = true;

    /// <summary>默认启用智能卡片底色（随壁纸取色并适配文字极性，docs/design/45、47）。</summary>
    public const bool DefaultSmartColor = true;

    /// <summary>默认卡片外观（设置页「恢复默认」与默认仪表盘共用这份唯一来源）。</summary>
    public static readonly CardAppearanceValues Defaults = new(
        DefaultOpacityPercent,
        DefaultBlurPx,
        DefaultBorder,
        DefaultSmartColor);

    /// <summary>把不透明度钳到合法范围（未知 / 越界按默认或边界处理）。</summary>
    public static int NormalizeOpacity(int? percent)
        => Math.Clamp(percent ?? DefaultOpacityPercent, MinOpacityPercent, MaxOpacityPercent);

    /// <summary>把模糊半径钳到合法范围。</summary>
    public static int NormalizeBlur(int? px)
        => Math.Clamp(px ?? DefaultBlurPx, MinBlurPx, MaxBlurPx);

    /// <summary>
    /// 从设置算出当前生效的卡片外观。
    /// 模糊值缺省（旧设置文件没有 <see cref="AppSettings.DashboardCardBlur" />）时按旧的
    /// <see cref="AppSettings.DashboardBlur" /> 开关映射（开 = 30px，关 = 0）。
    /// </summary>
    public static CardAppearanceValues Resolve(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var opacity = NormalizeOpacity(settings.DashboardCardOpacity);
        var blur = settings.DashboardCardBlur.HasValue
            ? NormalizeBlur(settings.DashboardCardBlur.Value)
            : (settings.DashboardBlur ? DefaultBlurPx : 0);

        return new CardAppearanceValues(opacity, blur, settings.DashboardCardBorder, settings.DashboardCardSmartColor);
    }

    /// <summary>
    /// 卡片底版填充色（CSS rgba）：颜色 RGB 取自官方扩展 token <see cref="ThemeTokens.GlassFillValue" />，
    /// 只把 alpha 换成用户设的不透明度（源头仍是 token，不在这里写颜色字面量）。
    /// </summary>
    public static string FillCss(int opacityPercent)
    {
        var fill = ThemeTokens.GlassFillValue;
        var alpha = NormalizeOpacity(opacityPercent) / 100.0;
        return string.Format(
            CultureInfo.InvariantCulture,
            "rgba({0}, {1}, {2}, {3:0.###})",
            fill.R,
            fill.G,
            fill.B,
            alpha);
    }
}
