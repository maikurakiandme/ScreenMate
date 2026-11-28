namespace ScreenMate.Core.Settings;

/// <summary>副屏布局模式（<see cref="AppSettings.LayoutMode" /> 的取值）。</summary>
public static class LayoutModes
{
    /// <summary>固定网格（按列数排布）。</summary>
    public const string Grid = "grid";

    /// <summary>自由布局（用户在副屏上拖拽出来的位置尺寸）。</summary>
    public const string Free = "free";
}
