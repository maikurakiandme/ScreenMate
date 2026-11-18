namespace ScreenMate.Core.Display;

/// <summary>
/// 显示器拓扑：主屏 + 副屏列表（带身份）。业务代码只依赖这个抽象，不直接调 EnumDisplayMonitors。
/// </summary>
public interface IDisplayTopology
{
    /// <summary>主屏矩形（光标裁剪的目标区域）。</summary>
    ScreenRect Primary { get; }

    /// <summary>全部显示器（含主屏）。</summary>
    IReadOnlyList<DisplayInfo> Screens { get; }

    /// <summary>副屏列表（不含主屏；v1 一次只接管其中一块，见 ISecondaryScreenProvider）。</summary>
    IReadOnlyList<DisplayInfo> SecondaryScreens { get; }

    bool HasSecondary => SecondaryScreens.Count > 0;

    /// <summary>重新枚举显示器（热插拔后调用）。</summary>
    void Refresh();

    /// <summary>拓扑发生变化时触发（含开发模拟模式的虚拟插拔）。</summary>
    event EventHandler? Changed;
}
