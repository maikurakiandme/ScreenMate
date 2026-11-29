using ScreenMate.Core.Display;

namespace ScreenMate.Core.Tests;

/// <summary>测试用的假显示器拓扑：可指定主屏与若干副屏（带 id）。属性可变，方便模拟热插拔 / 换主屏。</summary>
internal sealed class FakeTopology : IDisplayTopology
{
    public ScreenRect Primary { get; set; } = new(0, 0, 1920, 1080);

    public IReadOnlyList<DisplayInfo> SecondaryScreens { get; set; } = Array.Empty<DisplayInfo>();

    public IReadOnlyList<DisplayInfo> Screens { get; set; } = Array.Empty<DisplayInfo>();

    public bool HasSecondary => SecondaryScreens.Count > 0;

    public void Refresh()
    {
    }

    public event EventHandler? Changed
    {
        add { }
        remove { }
    }

    /// <summary>按矩形构造副屏列表（id 自动生成 DISPLAY-N）。</summary>
    public static FakeTopology WithSecondary(params ScreenRect[] screens)
        => new()
        {
            SecondaryScreens = screens
                .Select((rect, index) => new DisplayInfo($"DISPLAY-{index + 1}", $"副屏 {index + 1}", rect, IsPrimary: false))
                .ToList(),
        };
}
