namespace ScreenMate.Core.Display;

/// <summary>
/// 一块显示器的物理边界与 DPI。
///
/// DPI 的用途：光标位图是按显示器的缩放比例绘制的（100% = 32×32 物理像素，200% = 64×64），
/// 计算「光标图像会不会画到隔壁屏上」时必须按**主屏的 DPI** 换算光标尺寸，
/// 否则高缩放主屏 + 低缩放副屏这种组合会算漏（见 docs/design/13-cursor-boundary-and-layout.md）。
/// </summary>
public sealed record MonitorBounds(ScreenRect Rect, int Dpi)
{
    /// <summary>该显示器是否包含这个点（虚拟桌面物理像素）。</summary>
    public bool ContainsPoint(int x, int y)
        => x >= Rect.X && x < Rect.Right && y >= Rect.Y && y < Rect.Bottom;
}
