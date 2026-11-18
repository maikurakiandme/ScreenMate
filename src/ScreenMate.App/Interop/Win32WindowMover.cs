using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 窗口守卫用的搬运：只挪位置，不改尺寸。
///
/// 为什么只挪位置：SetWindowPos 一次调用同时改位置与尺寸时，尺寸会按「调用方线程的 DPI 上下文」
/// 换算成目标窗口的坐标空间，跨异缩放屏时会被缩放（实测 200% 主屏 ↔ 100% 副屏，尺寸忽大忽小）。
/// 只用 SWP_NOSIZE 移动，窗口的物理尺寸原样保留 —— 守卫的职责是「把窗口搬回主屏」，
/// 不是「顺手改用户的窗口大小」。
/// 托管窗口是另一回事：它要落到指定区域（见 Win32HostedWindowService.Move 的两段式）。
/// </summary>
public sealed class Win32WindowMover : IWindowMover
{
    public void Move(nint handle, ScreenRect target)
    {
        NativeMethods.SetWindowPos(
            handle,
            IntPtr.Zero,
            target.X,
            target.Y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }
}
