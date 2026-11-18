using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>光标裁剪的抽象（v1 = Win32 ClipCursor；v2 = 无需裁剪，专用显示器物理隔离）。</summary>
public interface ICursorClipper
{
    /// <summary>把光标限制在指定矩形内；成功返回 true。</summary>
    bool ClipTo(ScreenRect rect);

    /// <summary>解除裁剪。</summary>
    void Release();

    /// <summary>
    /// 当前生效的裁剪矩形（物理像素）；没有裁剪时返回 null。
    /// 用来发现「被其他程序改写或解除裁剪」（见 docs/design/10-takeover-robustness.md）。
    /// </summary>
    ScreenRect? GetCurrentClip();
}
