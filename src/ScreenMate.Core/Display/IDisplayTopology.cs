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

    /// <summary>重新枚举显示器（热插拔后调用）。</summary>
    void Refresh();

    /// <summary>拓扑发生变化时触发（含开发模拟模式的虚拟插拔）。</summary>
    event EventHandler? Changed;
}
