using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>接缝边：主屏的哪条边与其它显示器相邻（光标越过那条边就会画到旁边的屏上）。</summary>
public enum SeamEdge
{
    /// <summary>没有相邻的边（只有一块屏，或别的屏都不挨着）。</summary>
    None,

    /// <summary>左边缘。</summary>
    Left,

    /// <summary>右边缘。</summary>
    Right,

    /// <summary>上边缘。</summary>
    Top,

    /// <summary>下边缘。</summary>
    Bottom,
}

/// <summary>
/// 接缝区：主屏与副屏相邻的那条边上的「接管带」。
///
/// <para><b>为什么需要它</b>：<c>ClipCursor</c> 只约束热点位置，管不到光标**位图**画到哪
/// （见 docs/research/06-cursor-spill-across-monitors.md）。
/// 热点贴到接缝时，光标图像会越过接缝画到副屏上；在异缩放（主屏 200% / 副屏 100%）下，
/// 那一截还是按主屏的缩放栅格化的 → 在副屏上看起来是一只**放大一倍**的鼠标。
///
/// <para><b>接管带怎么算</b>：只有「热点离接缝足够近、光标墨迹真的越过接缝」时才需要接管，
/// 所以接管带宽度 = 该方向的墨迹延伸（不是整个光标位图框）。
///
/// <para><b>范围</b>：只覆盖「副屏真的跟主屏相邻」的那一段
/// （副屏只跟主屏下半部分相邻时，主屏顶部那截不需要接管）。
///
/// <para><b>迟滞</b>：进入用 <see cref="EnterDistance"/>，离开用 <see cref="ExitDistance"/>
/// （两者差 <see cref="Hysteresis"/>），避免鼠标在带边缘来回抖动时反复接管/退出（会闪）。
/// </para>
/// </summary>
public readonly record struct SeamCursorZone(
    ScreenRect Primary,
    SeamEdge Edge,
    int CrossDistance,
    int EnterDistance,
    int ExitDistance,
    ScreenRect Range)
{
    /// <summary>
    /// 默认迟滞（物理像素）：进出带差这么多，鼠标在带边缘抖动也不会来回切。
    ///
    /// 16px 太小（真机实测：鼠标在接缝附近移动时，接管/交回每秒来回一次 →
    /// 每次交接都是一个「系统光标闪一下」的碎片窗口，频率很高）。
    /// 64px（约 32 逻辑像素 @200%）能把交接频率压到可忽略。
    /// </summary>
    public const int Hysteresis = 64;

    /// <summary>
    /// 默认提前量（物理像素）：进带判定比「真会越界」宽多少。
    ///
    /// 智能模式（接缝裁剪）实际传的是 <c>SeamClipPlanner.EngageMargin</c>（6px）——
    /// 裁剪变体未生效期间位置内缩一直在兜底（不变式），接管不用抢跑；
    /// 保守的历史默认（200px）留给老调用方与测试。
    /// </summary>
    public const int DefaultPreRoll = 200;

    /// <summary>热点是否已进入接管带（应当接管）。</summary>
    public bool IsInEnterArea(int x, int y, int crossLead = 0) => IsNearEdge(x, y, EnterDistance, crossLead);

    /// <summary>光标真正会越过接缝的距离（= 该方向的墨迹延伸）。</summary>
    public int CrossingDistance => CrossDistance;

    /// <summary>热点是否还在接管带内（含迟滞余量；已经接管时用它决定是否继续接管）。</summary>
    public bool IsInExitArea(int x, int y, int crossLead = 0) => IsNearEdge(x, y, ExitDistance, crossLead);

    /// <summary>
    /// 热点是否在「墨迹可能碰到副屏」的横向带内（不管距接缝多远）。
    ///
    /// 裁剪矩形按它切换：带内用内缩矩形，带外放开到主屏完整矩形——
    /// 没有相邻屏的角落段（比如副屏竖直居中时主屏右缘的上下两段）
    /// 光标应该能顶到屏幕边缘，和单屏一致。
    /// <paramref name="crossLead"/>：提前量，盖住裁剪矩形切换的时延（速度 × 轮询间隔）。
    /// </summary>
    public bool IsInCrossBand(int x, int y, int crossLead = 0)
    {
        if (Range.IsEmpty)
        {
            return false;
        }

        var lead = Math.Max(0, crossLead);
        return Edge switch
        {
            SeamEdge.Right or SeamEdge.Left =>
                x >= Range.X && x < Range.Right
                && y >= Range.Y - lead && y < Range.Bottom + lead,
            SeamEdge.Top or SeamEdge.Bottom =>
                y >= Range.Y && y < Range.Bottom
                && x >= Range.X - lead && x < Range.Right + lead,
            _ => false,
        };
    }

    private bool IsNearEdge(int x, int y, int distance, int crossLead)
    {
        if (distance <= 0)
        {
            return false;
        }

        // 必须落在接缝的实际范围里（副屏只跟主屏的一部分相邻时，只在那一段接管）。
        if (!IsInCrossBand(x, y, crossLead))
        {
            return false;
        }

        return Edge switch
        {
            SeamEdge.Right => x >= Primary.Right - distance,
            SeamEdge.Left => x < Primary.X + distance,
            SeamEdge.Top => y < Primary.Y + distance,
            SeamEdge.Bottom => y >= Primary.Bottom - distance,
            _ => false,
        };
    }
}

/// <summary>接缝区的计算（纯几何，可单测）。</summary>
public static class SeamCursorZones
{
    /// <summary>
    /// 算出主屏的接缝接管带。
    ///
    /// 只有「该方向的墨迹延伸 &gt; 0」且「那条边确实挨着别的显示器」时才产生接管带。
    /// </summary>
    public static IReadOnlyList<SeamCursorZone> Compute(
        ScreenRect primary,
        IReadOnlyList<MonitorBounds>? others,
        CursorMetrics metrics,
        int primaryDpi,
        int preRoll = SeamCursorZone.DefaultPreRoll)
    {
        var zones = new List<SeamCursorZone>();
        if (primary.IsEmpty)
        {
            return zones;
        }

        var ink = CursorBoundary.GetInk(metrics, primaryDpi);
        var spills = CursorBoundary.ComputeSpillRects(primary, ink);
        var monitorList = others ?? Array.Empty<MonitorBounds>();

        foreach (var edge in new[] { SeamEdge.Right, SeamEdge.Left, SeamEdge.Bottom, SeamEdge.Top })
        {
            var distance = edge switch
            {
                SeamEdge.Right => ink.Right,
                SeamEdge.Left => ink.Left,
                SeamEdge.Bottom => ink.Down,
                SeamEdge.Top => ink.Up,
                _ => 0,
            };

            if (distance <= 0)
            {
                continue;
            }

            var spill = edge switch
            {
                SeamEdge.Right => spills.Right,
                SeamEdge.Left => spills.Left,
                SeamEdge.Bottom => spills.Bottom,
                SeamEdge.Top => spills.Top,
                _ => default,
            };

            // 相邻显示器 = 与该方向溢出矩形相交的（只看真正挨着的那几块）。
            var adjacent = new List<MonitorBounds>();
            foreach (var other in monitorList)
            {
                if (!other.Rect.IsEmpty && spill.IntersectsWith(other.Rect))
                {
                    adjacent.Add(other);
                }
            }

            if (adjacent.Count == 0)
            {
                continue;
            }

            var range = ComputeRange(primary, edge, adjacent, ink);
            if (range.IsEmpty)
            {
                continue;
            }

            // 接管带 = 真正会越界的距离 + 提前量（提前接管的余量）。
            var enter = distance + Math.Max(0, preRoll);
            zones.Add(new SeamCursorZone(primary, edge, distance, enter, enter + SeamCursorZone.Hysteresis, range));
        }

        return zones;
    }

    /// <summary>
    /// 接缝的实际覆盖范围（副屏与主屏真正相邻的那一段，按墨迹外扩）。
    ///
    /// **光标图像会从接缝两端「探出头」**：墨迹在横向有延伸（箭头向下约 40 物理像素），
    /// 热点在相邻段**外侧**一点点时墨迹仍能碰到副屏的角落 → 覆盖段要按墨迹外扩：
    /// 上边外扩墨迹的下延伸、下边外扩上延伸（左/右接缝如此，上/下接缝对称）。
    /// 反过来，**没有相邻屏的角落段不受限**（比如副屏竖直居中时主屏右缘的上下两段）——
    /// 那里光标能顶到屏幕边缘，和单屏一致（2026-11-29 真机验证反馈修复）。
    /// </summary>
    private static ScreenRect ComputeRange(
        ScreenRect primary,
        SeamEdge edge,
        IReadOnlyList<MonitorBounds> adjacent,
        CursorBoundary.Ink ink)
    {
        var min = int.MaxValue;
        var max = int.MinValue;

        foreach (var other in adjacent)
        {
            if (edge is SeamEdge.Right or SeamEdge.Left)
            {
                // 热点在 [top − 墨迹下延伸, bottom + 墨迹上延伸] 内，墨迹才可能碰到这块屏。
                var top = other.Rect.Y - ink.Down;
                var bottom = other.Rect.Bottom + ink.Up;
                min = Math.Min(min, top);
                max = Math.Max(max, bottom);
            }
            else
            {
                var left = other.Rect.X - ink.Right;
                var right = other.Rect.Right + ink.Left;
                min = Math.Min(min, left);
                max = Math.Max(max, right);
            }
        }

        // 只保留主屏范围内的部分（光标不会离开主屏）。
        if (edge is SeamEdge.Right or SeamEdge.Left)
        {
            min = Math.Max(min, primary.Y);
            max = Math.Min(max, primary.Bottom);
        }
        else
        {
            min = Math.Max(min, primary.X);
            max = Math.Min(max, primary.Right);
        }

        if (max <= min)
        {
            return default;
        }

        return edge switch
        {
            SeamEdge.Right => new ScreenRect(primary.X, min, primary.Width, max - min),
            SeamEdge.Left => new ScreenRect(primary.X, min, primary.Width, max - min),
            SeamEdge.Bottom => new ScreenRect(min, primary.Y, max - min, primary.Height),
            SeamEdge.Top => new ScreenRect(min, primary.Y, max - min, primary.Height),
            _ => default,
        };
    }

    /// <summary>热点是否落在任何一个接管带内（应当接管）。</summary>
    public static bool ShouldTakeOver(IReadOnlyList<SeamCursorZone> zones, int x, int y, int crossLead = 0)
    {
        foreach (var zone in zones)
        {
            if (zone.IsInEnterArea(x, y, crossLead))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>热点是否还在接管带内（含迟滞；已经接管时用它决定是否继续接管）。</summary>
    public static bool ShouldKeep(IReadOnlyList<SeamCursorZone> zones, int x, int y, int crossLead = 0)
    {
        foreach (var zone in zones)
        {
            if (zone.IsInExitArea(x, y, crossLead))
            {
                return true;
            }
        }

        return false;
    }
}
