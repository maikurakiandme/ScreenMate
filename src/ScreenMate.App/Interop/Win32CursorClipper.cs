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
}
