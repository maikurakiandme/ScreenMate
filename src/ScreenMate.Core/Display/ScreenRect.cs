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

    /// <summary>与另一矩形的重叠面积（不相交则为 0）。</summary>
    public long IntersectArea(ScreenRect other)
    {
        var width = Math.Min(Right, other.Right) - Math.Max(X, other.X);
        var height = Math.Min(Bottom, other.Bottom) - Math.Max(Y, other.Y);
        if (width <= 0 || height <= 0)
        {
            return 0;
        }

        return (long)width * height;
    }

    /// <summary>
    /// 窗口是否「算在」某块屏上：与该屏的重叠面积超过自身面积的一半。
    ///
    /// 只看「是否相交」太粗：一个宽度超过主屏的窗口（比如 2906 宽的主屏上只放得下 2880）
    /// 会探出副屏几像素，却会被守卫当成越界窗口反复搬动、还会被改宽度。
    /// 只看「中心点在哪」也粗：半个窗口跨过去时中心还在主屏，用户却认为它已经搬到副屏上了。
    /// 面积过半是折中：真正搬到副屏上的窗口会被搬回，只是探出一点的不动。
    /// </summary>
    public bool IsMostlyOn(ScreenRect screen)
    {
        var area = (long)Width * Height;
        if (area <= 0)
        {
            return false;
        }

        return IntersectArea(screen) * 2 > area;
    }

    /// <summary>是否完全包含另一矩形。</summary>
    public bool Contains(ScreenRect other)
        => other.X >= X && other.Y >= Y && other.Right <= Right && other.Bottom <= Bottom;

    /// <summary>平移后的矩形（虚拟接缝靠它把副屏在虚拟桌面上挪开，见 SeamGapPlanner）。</summary>
    public ScreenRect Moved(int dx, int dy)
        => new(X + dx, Y + dy, Width, Height);

    public override string ToString() => $"{X},{Y} {Width}x{Height}";
}
