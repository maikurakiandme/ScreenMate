namespace ScreenMate.Core.Settings;

/// <summary>
/// 一张卡片在副屏上的位置与尺寸。
///
/// 存**比例**（0..1，相对副屏可用区域）而不是像素：
/// 副屏分辨率、缩放比例变了以后，同一份布局仍然按同样的相对位置还原。
///
/// 语义见 docs/design/13-cursor-boundary-and-layout.md。
/// </summary>
public sealed class LayoutItem
{
    /// <summary>卡片标识（= 插件 id）。</summary>
    public string PluginId { get; set; } = string.Empty;

    /// <summary>左边距（0..1，相对副屏宽）。</summary>
    public double X { get; set; }

    /// <summary>上边距（0..1，相对副屏高）。</summary>
    public double Y { get; set; }

    /// <summary>宽度（0..1，相对副屏宽）。</summary>
    public double W { get; set; }

    /// <summary>高度（0..1，相对副屏高）。</summary>
    public double H { get; set; }
}
