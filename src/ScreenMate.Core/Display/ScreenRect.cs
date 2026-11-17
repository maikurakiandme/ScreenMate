namespace ScreenMate.Core.Display;

/// <summary>
/// 虚拟桌面上的物理像素矩形（不依赖任何 UI 框架；Win32 坐标系，负数表示主屏左侧的屏幕）。
/// </summary>
public readonly record struct ScreenRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    /// <summary>是否与另一矩形相交（面积重叠才算，边缘相接不算）。</summary>
    public bool IntersectsWith(ScreenRect other)
        => X < other.Right && other.X < Right && Y < other.Bottom && other.Y < Bottom;

    /// <summary>是否完全包含另一矩形。</summary>
    public bool Contains(ScreenRect other)
        => other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    public override string ToString() => $"{X},{Y} {Width}x{Height}";
}
