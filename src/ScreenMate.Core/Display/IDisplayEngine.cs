namespace ScreenMate.Core.Display;

/// <summary>
/// 显示器交互的唯一边界（双引擎解耦，见 docs/design/01-v1-architecture.md）。
/// 业务代码不直接调用 ClipCursor / SetDisplayConfig 等 Win32 显示 API。
/// v1 实现：CompatEngine（光标裁剪 + 置顶容器）；v2：ProEngine（Specialized Display + 合成器）。
/// </summary>
public interface IDisplayEngine
{
    /// <summary>当前环境是否支持该引擎（如 ProEngine 检测系统版本与权限）。</summary>
    bool IsAvailable { get; }

    /// <summary>进入接管：容器上屏 + 光标裁剪。</summary>
    Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default);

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

/// <summary>进入接管时的环境描述（物理像素坐标）。</summary>
public sealed record TakeoverContext(ScreenRect PrimaryScreen, ScreenRect SecondaryScreen);
