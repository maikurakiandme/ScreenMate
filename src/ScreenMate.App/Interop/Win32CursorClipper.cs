using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 光标裁剪的 Win32 实现（ClipCursor）。
///
/// <para><b>ClipCursor 是会话级状态，进程被强杀时不会自动解除</b>
/// （2026-12-05 真机：杀进程后鼠标卡在主屏边缘）→ 退出路径兜底见 <see cref="ReleaseIfHeld"/>，
/// 强杀 / 崩溃兜底见 <c>CursorGuard</c>（看门狗在主进程死后解除裁剪）。</para>
///
/// <para>解除裁剪必须传 NULL（IntPtr.Zero），不要传全零矩形。</para>
/// </summary>
public sealed class Win32CursorClipper : ICursorClipper
{
    /// <summary>本进程是否正装着裁剪矩形（任意实例；退出兜底时只在我们动过手时才解除，不碰别人的裁剪）。</summary>
    private static bool _clipHeld;

    public bool ClipTo(ScreenRect rect)
    {
        var r = new NativeMethods.RECT
        {
            Left = rect.X,
            Top = rect.Y,
            Right = rect.Right,
            Bottom = rect.Bottom,
        };

        var ok = NativeMethods.ClipCursor(ref r);
        if (ok)
        {
            _clipHeld = true;
        }

        return ok;
    }

    public void Release()
    {
        // 解除裁剪 = 传 NULL（系统不会在进程退出时替我们解除，自己动手）。
        NativeMethods.ClipCursor(IntPtr.Zero);
        _clipHeld = false;
    }

    /// <summary>退出路径兜底：只在本进程装着裁剪矩形时才解除（别的程序设置的裁剪不碰）。</summary>
    public static void ReleaseIfHeld()
    {
        if (!_clipHeld)
        {
            return;
        }

        NativeMethods.ClipCursor(IntPtr.Zero);
        _clipHeld = false;
    }

    /// <summary>
    /// 当前生效的裁剪矩形（GetClipCursor）。
    /// 本进程是 Per-Monitor V2 感知，返回的是物理像素；没裁剪时 Win32 给 (-32000,-32000) 之类的值。
    /// </summary>
    public ScreenRect? GetCurrentClip()
    {
        if (!NativeMethods.GetClipCursor(out var rect))
        {
            return null;
        }

        // 解除裁剪时 Win32 返回 (-32000,-32000,-32000,-32000)。
        if (rect.Left <= -32000 && rect.Top <= -32000)
        {
            return null;
        }

        return new ScreenRect(
            rect.Left,
            rect.Top,
            rect.Right - rect.Left,
            rect.Bottom - rect.Top);
    }

    /// <summary>当前光标位置（虚拟桌面物理像素）。</summary>
    public bool TryGetCursorPosition(out int x, out int y)
    {
        if (!NativeMethods.GetCursorPos(out var point))
        {
            x = 0;
            y = 0;
            return false;
        }

        x = point.X;
        y = point.Y;
        return true;
    }

    /// <summary>把光标移到指定位置（虚拟桌面物理像素）。</summary>
    public bool MoveCursorTo(int x, int y) => NativeMethods.SetCursorPos(x, y);
}
