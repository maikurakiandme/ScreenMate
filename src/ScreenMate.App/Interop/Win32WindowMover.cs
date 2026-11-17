using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>窗口搬运（SetWindowPos；不改变 z 序、不抢焦点）。</summary>
public sealed class Win32WindowMover : IWindowMover
{
    public void Move(nint handle, ScreenRect target)
    {
        NativeMethods.SetWindowPos(
            handle,
            IntPtr.Zero,
            target.X,
            target.Y,
            target.Width,
            target.Height,
            NativeMethods.SWP_NOZORDER | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_NOOWNERZORDER);
    }
}
