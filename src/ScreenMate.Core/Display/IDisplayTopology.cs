namespace ScreenMate.Core.Display;

/// <summary>
/// 显示器拓扑：主屏 + 副屏列表。业务代码只依赖这个抽象，不直接调 EnumDisplayMonitors。
/// </summary>
public interface IDisplayTopology
{
    /// <summary>主屏矩形（光标裁剪的目标区域）。</summary>
    ScreenRect Primary { get; }

    /// <summary>副屏矩形列表（v1 只接管其中一块）。</summary>
    IReadOnlyList<ScreenRect> SecondaryScreens { get; }

    bool HasSecondary => SecondaryScreens.Count > 0;
}
