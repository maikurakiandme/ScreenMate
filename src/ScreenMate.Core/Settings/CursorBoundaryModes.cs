namespace ScreenMate.Core.Settings;

/// <summary>光标边界模式（settings.json 的 <c>cursorBoundaryMode</c>）。</summary>
public static class CursorBoundaryModes
{
    /// <summary>精确：光标能到屏幕最边缘（与单屏一致），副屏边缘可能出现光标碎片。</summary>
    public const string Exact = "exact";

    /// <summary>保守：裁剪矩形内缩，光标图像绝不越界，代价是屏幕边缘差一点够不到。</summary>
    public const string Conservative = "conservative";

    /// <summary>是否是保守模式（未知值一律当精确处理）。</summary>
    public static bool IsConservative(string? mode)
        => string.Equals(mode, Conservative, StringComparison.OrdinalIgnoreCase);
}
