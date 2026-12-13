using System.Collections.Generic;

namespace ScreenMate.Core.Display;

/// <summary>
/// 按坐标查显示器 DPI 的纯逻辑（2026-12-13 从组合根下沉：App 层不写可测逻辑）。
/// 给光标度量算「光标图像尺寸」用（异缩放屏上 1 物理像素 ≠ 1 光标像素）。
/// </summary>
public static class DisplayDpiLookup
{
    /// <summary>某个坐标所在显示器的 DPI（取不到按 96 处理）。</summary>
    public static int DpiAt(IReadOnlyList<DisplayInfo>? screens, int x, int y)
    {
        if (screens is null)
        {
            return 96;
        }

        foreach (var screen in screens)
        {
            var rect = screen.Rect;
            if (x >= rect.X && x < rect.Right && y >= rect.Y && y < rect.Bottom)
            {
                return screen.Dpi > 0 ? screen.Dpi : 96;
            }
        }

        return 96;
    }
}
