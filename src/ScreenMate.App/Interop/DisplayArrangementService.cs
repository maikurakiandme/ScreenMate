using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Interop;

/// <summary>
/// 「无接缝布局」的 App 层实现（docs/design/37）。
///
/// <para><b>做什么</b>：接管期间把副屏在虚拟桌面上挪到与主屏**不共享任何一条边**的位置。
/// 主屏四条边的外侧就不属于任何显示器 → 光标越界的墨迹没有屏幕可画 → 碎片物理上不存在，
/// 且不需要任何位置内缩（死区为零）。**与应用是否接管鼠标、用什么光标完全无关**。</para>
///
/// <para><b>只支持一块副屏</b>（产品边界）：多副屏时挪动一块会与另一块产生新的接缝，
/// 计划器没有覆盖这种情况 → 直接不动，继续用现有的接缝防护。</para>
///
/// <para><b>dev-sim 不动</b>：模拟副屏在物理上不存在，改显示配置没有意义。</para>
/// </summary>
public sealed class DisplayArrangementService : IDisplayArrangement
{
    /// <summary>应用 / 还原会触发拓扑变化事件；这段时间内不让拓扑对账插手（避免自激循环）。</summary>
    private static readonly TimeSpan SuppressWindow = TimeSpan.FromSeconds(3);

    /// <summary>
    /// 判定「顶着边缘往外推」需要连续多少拍（16ms 一拍）满足「坐标不动 + 有新鼠标事件」。
    ///
    /// 3 拍 ≈ 48ms：太短会把「刚好停在边缘」误判成推；太长会让过界手势发涩。
    /// </summary>
    private const int RequiredPushTicks = 3;

    private readonly DisplayArrangement _inner;
    private readonly IDisplayTopology _topology;
    private readonly Func<bool> _isSimulated;
    private readonly Func<bool> _isClipSuspended;
    private readonly Func<MousePositionTracker?> _tracker;
    private readonly Action<TimeSpan> _suppressTopologyEvents;
    private readonly IAppLog _log;
    private readonly bool _enabled;

    /// <summary>应用时的主屏 / 副屏（挪之前）/ 副屏（挪之后）。</summary>
    private ScreenRect _primary;
    private ScreenRect _secondaryBefore;
    private ScreenRect _secondaryAfter;

    /// <summary>推力检测的上一拍状态。</summary>
    private long _lastEventCount;
    private int _lastX;
    private int _lastY;
    private int _pushTicks;

    public DisplayArrangementService(
        DisplayArrangement inner,
        IDisplayTopology topology,
        Func<bool> isSimulated,
        Action<TimeSpan> suppressTopologyEvents,
        IAppLog log,
        bool enabled = true,
        Func<bool>? isClipSuspended = null,
        Func<MousePositionTracker?>? tracker = null)
    {
        _inner = inner;
        _topology = topology;
        _isSimulated = isSimulated;
        _suppressTopologyEvents = suppressTopologyEvents;
        _log = log;
        _enabled = enabled;
        _isClipSuspended = isClipSuspended ?? (() => false);
        _tracker = tracker ?? (() => null);
    }

    /// <summary>当前是否处于「我们改过布局」的状态（还原过就变 false）。</summary>
    public bool IsApplied { get; private set; }

    public bool TryApplySeamFree(
        ScreenRect primary,
        string secondaryId,
        ScreenRect secondaryRect,
        out ScreenRect applied)
    {
        applied = secondaryRect;

        if (!_enabled)
        {
            return false;
        }

        if (_isSimulated())
        {
            _log.Info("开发模拟副屏：跳过无接缝布局（模拟屏在物理上不存在）。");
            return false;
        }

        var secondaries = _topology.SecondaryScreens;
        if (secondaries.Count != 1)
        {
            _log.Info($"副屏数量为 {secondaries.Count}（不是 1）→ 跳过无接缝布局，继续用现有接缝防护。");
            return false;
        }

        var plan = SeamFreePlanner.Plan(primary, secondaryId, secondaryRect);
        if (plan.Kind == SeamFreeKind.AlreadyFree)
        {
            _log.Info($"副屏 {secondaryId} 已与主屏不共享任何一条边 → 无需挪动。");
            return false;
        }

        if (plan.Kind == SeamFreeKind.CannotFix)
        {
            _log.Info("副屏在主屏正上 / 正下方且横向有重叠：只挪纵向消不掉接缝（横向位置被 Windows 当派生量忽略）"
                + " → 保持现有接缝防护（位图裁剪 + 位置内缩）。");
            return false;
        }

        _suppressTopologyEvents(SuppressWindow);

        // 先重新枚举一次：调用方手里的矩形可能是陈旧的（例如刚还原过布局）。
        _topology.Refresh();
        var fresh = _topology.SecondaryScreens.FirstOrDefault(s => s.Rect.Width == secondaryRect.Width
            && s.Rect.Height == secondaryRect.Height);
        if (fresh is null)
        {
            _log.Warn("重新枚举后找不到副屏 → 不做任何改动。");
            return false;
        }

        secondaryRect = fresh.Rect;
        plan = SeamFreePlanner.Plan(_topology.Primary, secondaryId, secondaryRect);
        if (plan.Kind == SeamFreeKind.AlreadyFree)
        {
            _log.Info("重新枚举后副屏已与主屏不共享任何一条边 → 无需挪动。");
            return false;
        }

        if (plan.Kind == SeamFreeKind.CannotFix)
        {
            _log.Info("重新枚举后判定无法消除接缝（副屏在主屏正上 / 正下方）→ 保持现有接缝防护。");
            return false;
        }

        if (!_inner.TryMoveSource(secondaryRect, plan.To, out applied, message => _log.Info(message)))
        {
            _log.Warn("无接缝布局应用失败 → 继续用现有接缝防护（位图裁剪 + 位置内缩）。");
            return false;
        }

        // 重新枚举：容器定位 / 窗口守卫 / 接缝带都要按新矩形算。
        _topology.Refresh();

        // **应用后必须验证**：Windows 可能把布局重排（比如把缝吸掉），请求值不等于实际值。
        // 实际仍然共享边 → 白改一场还多闪一下屏幕 → 立刻还原并回退到现有接缝防护。
        var actual = _topology.SecondaryScreens.FirstOrDefault(s => s.Rect.Width == secondaryRect.Width
            && s.Rect.Height == secondaryRect.Height)?.Rect ?? applied;

        if (!SeamFreePlanner.SharesNoEdge(_topology.Primary, actual))
        {
            _log.Warn($"应用后副屏仍在 {actual}，与主屏 {_topology.Primary} 仍共享边 → 还原并回退到现有接缝防护。");
            _inner.Restore(message => _log.Info(message));
            _topology.Refresh();
            return false;
        }

        IsApplied = true;
        _primary = primary;
        _secondaryBefore = secondaryRect;
        _secondaryAfter = actual;
        _pushTicks = 0;

        // 主进程崩了没人能还原布局 → 拉起看门狗子进程守着（只在有还原记录时才会动显示配置）。
        CursorGuard.Start(Environment.ProcessId, message => _log.Info(message));
        return true;
    }

    /// <summary>
    /// 过界手势 / 布局编辑期间的光标跨屏映射。
    ///
    /// <para><b>为什么需要</b>：副屏被挪到主屏上方后，**物理上它仍在主屏右边**，
    /// 但桌面上它不与主屏共享边 → 往右推会撞上一片「没有屏幕的地方」。</para>
    ///
    /// <para><b>为什么不能靠「光标进入无人区」触发</b>（2026-12-07 真机实测）：
    /// Windows 把光标限制在<b>显示器矩形的并集</b>内 —— <c>SetCursorPos(3000,900)</c> 被夹回
    /// <c>(2879,900)</c>，而落在副屏矩形内的目标全部命中。所以光标<b>永远进不了无人区</b>，
    /// 必须换成「检测用户正顶着边缘往外推」：
    /// 鼠标钩子在光标被顶住时<b>仍会</b>持续收到移动事件，但坐标不变 ——
    /// 「事件数在涨 + 坐标不动」= 正在推。</para>
    ///
    /// <para>裁剪生效时（未解锁）直接返回，不干扰正常接管。</para>
    /// </summary>
    /// <returns>是否做了映射。</returns>
    public bool WarpIfStranded()
    {
        if (!IsApplied || !_isClipSuspended())
        {
            _pushTicks = 0;
            return false;
        }

        var tracker = _tracker();
        if (tracker is null)
        {
            return false;
        }

        var clipper = new Win32CursorClipper();
        if (!clipper.TryGetCursorPosition(out var x, out var y))
        {
            return false;
        }

        var count = tracker.MoveEventCount;
        var hadEvents = count != _lastEventCount;

        // 只看**过界方向**的坐标动没动：Windows 会让被顶住的光标沿着显示器边界**滑动**
        // （实测 SetCursorPos(2900,1700) → 读回 (2900,-1)），另一轴在变不代表「没顶住」。
        var horizontal = SeamFreePlanner.IsHorizontalCrossing(_primary, _secondaryBefore);
        var pinnedUnchanged = horizontal ? x == _lastX : y == _lastY;

        _lastX = x;
        _lastY = y;
        _lastEventCount = count;

        if (!hadEvents || !pinnedUnchanged)
        {
            // 没新事件（手没动）或过界方向还能走 → 不是在顶墙。
            _pushTicks = 0;
            return false;
        }

        var point = new ScreenRect(x, y, 1, 1);
        var onPrimary = _primary.Contains(point);
        var onSecondary = _secondaryAfter.Contains(point);
        if (!onPrimary && !onSecondary)
        {
            _pushTicks = 0;
            return false;
        }

        if (!SeamFreePlanner.TryMapAcross(
                _primary,
                _secondaryBefore,
                _secondaryAfter,
                x,
                y,
                onPrimary,
                out var targetX,
                out var targetY))
        {
            _pushTicks = 0;
            return false;
        }

        _pushTicks++;
        if (_pushTicks < RequiredPushTicks)
        {
            return false;
        }

        _pushTicks = 0;
        if (!clipper.MoveCursorTo(targetX, targetY))
        {
            return false;
        }

        _log.Info($"过界映射：光标 ({x},{y}) 顶着{(onPrimary ? "主屏" : "副屏")}边缘推"
            + $" → {(onPrimary ? "副屏" : "主屏")} ({targetX},{targetY})。");
        return true;
    }

    public void Restore()
    {
        if (!IsApplied)
        {
            return;
        }

        try
        {
            _suppressTopologyEvents(SuppressWindow);
            var ok = _inner.Restore(message => _log.Info(message));
            _log.Info(ok ? "显示布局已还原为用户原布局。" : "显示布局还原失败（重启系统会自动恢复）。");
        }
        catch (Exception ex)
        {
            _log.Error("还原显示布局失败（重启系统会自动恢复）。", ex);
        }
        finally
        {
            _topology.Refresh();
            IsApplied = false;
            _pushTicks = 0;
        }
    }
}
