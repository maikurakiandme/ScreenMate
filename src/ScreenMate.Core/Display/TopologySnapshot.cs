namespace ScreenMate.Core.Display;

/// <summary>
/// 显示器拓扑的一次快照（物理像素）：用于比较「上次对账时的拓扑」与「现在的拓扑」，
/// 得出该做什么（断开清理 / 迁移 / 自动接管），见 <see cref="TopologyChangePlanner" />。
///
/// 值语义比较（record）：<see cref="DisplayInfo" /> 是 record，
/// id / 矩形 / DPI 任一变化都算「拓扑变了」。
/// </summary>
public sealed record TopologySnapshot(
    ScreenRect Primary,
    IReadOnlyList<DisplayInfo> Screens,
    DisplayInfo? Target)
{
    /// <summary>抓取当前拓扑快照（Target = 副屏选择器当前选中的接管目标）。</summary>
    public static TopologySnapshot Capture(IDisplayTopology topology, ISecondaryScreenProvider? secondary = null)
    {
        var target = secondary?.Current ?? topology.SecondaryScreens.FirstOrDefault();
        return new TopologySnapshot(topology.Primary, topology.Screens.ToList(), target);
    }

    /// <summary>两份快照是否完全一致（主屏、全部屏幕、接管目标都没变）。</summary>
    public bool SameAs(TopologySnapshot other)
        => Primary.Equals(other.Primary)
           && Target == other.Target
           && Screens.SequenceEqual(other.Screens);
}
