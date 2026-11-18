using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 窗口守卫用的搬运：只挪位置，不改尺寸。
///
/// 为什么只挪位置：SetWindowPos 一次调用同时改位置与尺寸时，尺寸会按「调用方线程的 DPI 上下文」
/// 换算成目标窗口的坐标空间，跨异缩放屏时会被缩放（实测 200% 主屏 ↔ 100% 副屏，尺寸忽大忽小）。
///
/// 只用 SWP_NOSIZE 移动后，窗口的**逻辑尺寸**（用户在屏幕上看到的相对大小）保持不变，
/// 物理尺寸随目标屏的 DPI 按比例变化 —— 这正是 Windows 自己拖动窗口跨不同缩放屏幕时的行为。
/// 真机实测：窗口在副屏（96dpi）400x300 → 搬回主屏（192dpi）后物理 800x600，逻辑尺寸不变。
/// 守卫的职责是「把窗口搬回主屏」，不是「改用户的窗口大小」。
/// 托管窗口是另一回事：它要落到指定区域（见 Win32HostedWindowService.Move 的两段式）。
/// </summary>
public sealed class Win32WindowMover : IWindowMover
{
    private readonly Action<string>? _log;

    public Win32WindowMover(Action<string>? log = null)
    {
        _log = log;
    }

    public void Move(nint handle, ScreenRect target)
    {
        // 记下搬移前的物理矩形与该窗口的 DPI：搬回后物理尺寸会按 DPI 比例变，但逻辑尺寸不变。
        // 这行日志也是回归脚本判断「尺寸有没有被改坏」的依据。
        var before = "未知";
        if (NativeMethods.GetWindowRect(handle, out var rect))
        {
            var dpi = NativeMethods.GetDpiForWindow(handle);
            before = $"{rect.Left},{rect.Top} {rect.Right - rect.Left}x{rect.Bottom - rect.Top}@{dpi}dpi";
        }

        NativeMethods.SetWindowPos(
            handle,
            IntPtr.Zero,
            target.X,
            target.Y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);

        _log?.Invoke($"窗口守卫：已把越界窗口搬回主屏（{before} → {target.X},{target.Y}）");
    }
}
