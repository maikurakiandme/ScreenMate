using ScreenMate.Core.Takeover;

namespace ScreenMate.Core.Display;

/// <summary>
/// 显示器交互的唯一边界（双引擎解耦，见 docs/design/01-v1-architecture.md）。
/// 业务代码不直接调用 ClipCursor / SetDisplayConfig 等 Win32 显示 API。
/// v1 实现：CompatEngine（光标裁剪 + 置顶容器）；v2：ProEngine（Specialized Display + 合成器）。
/// </summary>
public interface IDisplayEngine
{
    // 2026-12-04：删掉了 IsAvailable（v2 专业模式作废后恒为 true、没有任何调用方 ——
    // 留着只会让人以为还有「引擎不可用」这条分支要维护）。

    /// <summary>进入接管：容器上屏 + 光标裁剪。</summary>
    Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default);

    /// <summary>
    /// 无缝迁移（拓扑变了但接管继续）：容器挪到新副屏 + 光标裁到新主屏 + 重算接缝边界。
    /// 不退出接管、不重置接缝裁剪的原始快照（<c>Prepare</c> 幂等，只换 DPI 换算基准）。
    /// 迁移失败由调用方回退到正常模式（见 TakeoverController.ReconcileTopologyAsync）。
    /// </summary>
    Task ReconfigureAsync(TakeoverContext context, CancellationToken cancellationToken = default);

    /// <summary>重申光标裁剪（看门狗调用，防止被其他程序解除）。</summary>
    void ReassertCursorClip();

    /// <summary>
    /// 光标硬约束（高频调用）：
    /// 裁剪矩形被清掉时立刻补上；光标已经跑到主屏外时直接拉回边界内。
    ///
    /// 存在的理由：Windows 在**焦点切换**时会清掉裁剪矩形（见 docs/design/10-takeover-robustness.md），
    /// 只靠 250ms 的看门狗，中间有近 0.25s 光标不受约束、能跑到副屏上。
    /// </summary>
    void ContainCursor();

    /// <summary>
    /// 临时挂起 / 恢复光标裁剪（过界手势用）。
    /// 挂起期间看门狗不再重申裁剪；恢复时立即重新裁剪。
    /// </summary>
    void SetCursorClipSuspended(bool suspended);

    /// <summary>退出接管：解除裁剪 + 撤下容器。</summary>
    Task ExitTakeoverAsync(CancellationToken cancellationToken = default);
}

/// <summary>
/// 进入接管时的环境描述（物理像素坐标）。
/// </summary>
/// <param name="PrimaryScreen">主屏矩形。</param>
/// <param name="SecondaryScreen">被接管的副屏矩形。</param>
/// <param name="Monitors">
/// 全部显示器（含主屏，带 DPI）。
/// 用来判断主屏哪条边与其它显示器相邻 —— 光标位图会画到边界外，
/// 这条边上的光标图像交给接缝裁剪处理（见 docs/design/21-seam-clipped-cursor.md）。
/// </param>
/// <param name="PrimaryDpi">主屏 DPI（光标按主屏 DPI 绘制，墨迹范围按它换算）。</param>
public sealed record TakeoverContext(
    ScreenRect PrimaryScreen,
    ScreenRect SecondaryScreen,
    IReadOnlyList<MonitorBounds>? Monitors = null,
    int PrimaryDpi = CursorBoundary.DefaultDpi);
