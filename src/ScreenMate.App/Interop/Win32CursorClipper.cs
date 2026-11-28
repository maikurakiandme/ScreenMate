using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>光标裁剪的 Win32 实现（ClipCursor；进程退出时系统自动解除，无需驱动级兜底）。</summary>
public sealed class Win32CursorClipper : ICursorClipper
{
    public bool ClipTo(ScreenRect rect)
    {
        var r = new NativeMethods.RECT
        {
            Left = rect.X,
            Top = rect.Y,
            Right = rect.Right,
            Bottom = rect.Bottom,
        };

        return NativeMethods.ClipCursor(ref r);
    }

    public void Release()
    {
        // 还原为整个虚拟桌面 = 解除裁剪。
        var r = new NativeMethods.RECT
        {
            Left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN),
            Top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN),
            Right = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN)
                + NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN),
            Bottom = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN)
                + NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN),
        };

        NativeMethods.ClipCursor(ref r);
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
