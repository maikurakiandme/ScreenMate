namespace ScreenMate.Core.Takeover;

/// <summary>
/// 光标图像的度量（物理像素）。
///
/// 关键事实：<c>ClipCursor</c> 约束的是光标**热点位置**，不是**位图绘制范围**。
/// 热点贴到屏幕边缘时，整张位图仍会画到边界外（见 docs/design/14-cursor-software-render.md）。
/// 所以要算出「图像会不会越界」，必须有位图尺寸与热点位置。
///
/// <paramref name="InkLeft"/> 等四个参数描述**不透明像素**相对热点的四向最大距离：
/// 位图框里大部分是留白，真正会画到屏幕外的只有墨迹部分。
/// 拿不到墨迹信息时（四个值都是 0）按位图框保守估算。
/// </summary>
/// <param name="Width">光标位图宽（物理像素）。</param>
/// <param name="Height">光标位图高（物理像素）。</param>
/// <param name="HotspotX">热点在位图中的 x（从左起，物理像素）。</param>
/// <param name="HotspotY">热点在位图中的 y（从上起，物理像素）。</param>
/// <param name="Dpi">该位图对应的 DPI（换算到别的显示器要用）。</param>
/// <param name="InkLeft">墨迹相对热点的向左最大距离（物理像素）。</param>
/// <param name="InkRight">墨迹相对热点的向右最大距离（物理像素）。</param>
/// <param name="InkUp">墨迹相对热点的向上最大距离（物理像素）。</param>
/// <param name="InkDown">墨迹相对热点的向下最大距离（物理像素）。</param>
public readonly record struct CursorMetrics(
    int Width,
    int Height,
    int HotspotX,
    int HotspotY,
    int Dpi,
    int InkLeft = 0,
    int InkRight = 0,
    int InkUp = 0,
    int InkDown = 0)
{
    /// <summary>取不到度量时的兜底（96 DPI 下 32×32 的箭头）。</summary>
    public static CursorMetrics Default => new(32, 32, 0, 0, 96);
}

/// <summary>光标度量的来源（Win32 实现在 App 层，Core 不碰平台 API）。</summary>
public interface ICursorMetricsProvider
{
    /// <summary>取当前光标的度量（位图尺寸 + 热点 + 墨迹范围 + 所在显示器 DPI）。</summary>
    CursorMetrics GetMetrics();
}
