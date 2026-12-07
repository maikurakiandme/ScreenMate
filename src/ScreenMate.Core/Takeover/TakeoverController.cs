using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Display;

namespace ScreenMate.Core.Takeover;

/// <summary>接管期间对外呈现的「副屏表面」（v1 = 全屏 WebView2 容器窗口）。</summary>
public interface ITakeoverSurface
{
    /// <summary>把内容表面上屏（覆盖指定副屏区域）。</summary>
    Task ShowAsync(ScreenRect target, CancellationToken cancellationToken = default);

    /// <summary>撤下内容表面。</summary>
    Task HideAsync(CancellationToken cancellationToken = default);
}

/// <summary>窗口守卫的启停（抽象出来便于单测与 v2 复用）。</summary>
public interface ITakeoverWindowGuard
{
    void Start();

    void Stop();
}

/// <summary>
/// 接管编排器：把「状态机 + 显示引擎 + 看门狗 + 窗口守卫」串成一条可执行的流水线。
/// 进入顺序（见 docs/design/01-v1-architecture.md）：确认副屏 → 容器上屏 → 看门狗 → 裁剪光标 → 守卫。
/// 退出逆序：先停守卫与看门狗，再解除裁剪，最后撤容器；任何一步失败不阻塞其余步骤。
/// </summary>
public sealed class TakeoverController
{
    /// <summary>
    /// 看门狗间隔：定期重申光标裁剪。
    /// 250ms 的理由：真机实测外部程序解除裁剪后，最坏要等一个间隔光标才能被拉回；
    /// 1s 间隔意味着光标有近 1 秒可以跑到副屏。250ms 把暴露窗口压到 1/4（见 docs/design/10-takeover-robustness.md）。
    /// </summary>
    public static readonly TimeSpan WatchdogInterval = TimeSpan.FromMilliseconds(250);

    /// <summary>
    /// 光标硬约束的轮询间隔。
    ///
    /// 理由：Windows 切换前台窗口时会清掉光标裁剪矩形（实测，见 docs/design/10-takeover-robustness.md），
    /// 只靠 250ms 的看门狗，焦点切换后有近 0.25s 光标能跑到副屏上。
    /// 16ms（约一帧）把「光标跑进副屏」的暴露窗口压到人眼看不见。
    /// </summary>
    public static readonly TimeSpan ContainmentInterval = TimeSpan.FromMilliseconds(16);

    private readonly TakeoverStateMachine _state = new();
    private readonly IDisplayTopology _topology;
    private readonly ISecondaryScreenProvider _secondary;
    private readonly IDisplayEngine _engine;
    private readonly IPeriodicTimer _watchdogTimer;
    private readonly IPeriodicTimer? _containmentTimer;
    private readonly ITakeoverWindowGuard _guard;
    private readonly TakeoverAutoPolicy _policy;
    private readonly IAppLog _log;
    private readonly IDisplayArrangement _arrangement;

    /// <summary>
    /// 状态迁移串行化闸门（2026-12-04 补）。
    ///
    /// <para><b>为什么需要</b>：<see cref="EnterAsync"/> 一进来就把状态机置成 Active，
    /// 然后 <c>await</c> 引擎上屏（容器窗口 → WebView2 初始化，冷启动几百毫秒到几秒）。
    /// 这个窗口里如果拓扑对账 / 紧急恢复 / 拔屏插进来（而「插上 dock 自动接管」恰好就是
    /// 拓扑事件最密集的时刻），它们会先把容器撤掉、定时器停掉、状态打成 Degraded；
    /// 随后 EnterAsync 从 await 恢复，<b>照样把看门狗 / 16ms 约束 / 窗口守卫全起来</b>
    /// → 光标被裁在主屏、副屏上什么都没有、状态机说「降级」，用户只能按紧急热键。
    /// 这就是「状态与现实脱节」的具体成因。</para>
    ///
    /// <para><b>怎么用</b>：所有会改状态机 / 启停定时器 / 动引擎的 public 方法都先
    /// <c>await _transition.WaitAsync()</c>，内部实现拆成 <c>…CoreAsync</c>（<b>不再自己拿锁</b>，
    /// 否则 SemaphoreSlim 不可重入 → 自己等自己）。</para>
    ///
    /// <para><b>为什么不会死锁</b>：用的是 <c>WaitAsync</c>（不是 <c>Wait</c>），
    /// 调用方都在 UI 线程上 await，等待期间消息循环照常转，
    /// 持锁的那个迁移的续体才能跑完。已持锁的路径里<b>不得</b>再调任何 public 迁移方法。</para>
    ///
    /// <para><b>不在闸门里的</b>：<see cref="SetInputMode"/> / <see cref="SetLayoutEditMode"/>
    /// （同步、只改两个标志 + 通知引擎挂起，引擎自己已有锁）与
    /// <see cref="ReassertCursorClip"/> / <see cref="ContainCursor"/>（高频轮询，不能被几秒的迁移堵住）。</para>
    /// </summary>
    private readonly SemaphoreSlim _transition = new(1, 1);

    public TakeoverController(
        IDisplayTopology topology,
        IDisplayEngine engine,
        IPeriodicTimer watchdogTimer,
        ITakeoverWindowGuard guard,
        IAppLog log,
        ISecondaryScreenProvider? secondary = null,
        IPeriodicTimer? containmentTimer = null,
        TakeoverAutoPolicy? autoPolicy = null,
        IDisplayArrangement? arrangement = null)
    {
        _topology = topology;
        _secondary = secondary ?? new SecondaryScreenProvider(topology);
        _engine = engine;
        _watchdogTimer = watchdogTimer;
        _guard = guard;
        _log = log;
        _containmentTimer = containmentTimer;
        _policy = autoPolicy ?? TakeoverAutoPolicy.Disabled;
        _arrangement = arrangement ?? NullDisplayArrangement.Instance;
    }

    /// <summary>
    /// 应用「无接缝布局」：把副屏挪到与主屏不共享任何一条边（docs/design/37）。
    ///
    /// <para><b>必须在引擎上屏 / 算裁剪矩形之前调用</b>：挪完之后副屏的桌面矩形变了，
    /// 容器定位、窗口守卫、光标接缝带全都要按新矩形算。
    /// 失败不阻塞接管 —— 继续用现有的接缝防护（位图裁剪 + 位置内缩）。</para>
    /// </summary>
    private void EnsureSeamFree()
    {
        if (_arrangement.IsApplied)
        {
            return;
        }

        try
        {
            var secondary = _secondary.Current;
            if (secondary is null)
            {
                return;
            }

            if (_arrangement.TryApplySeamFree(_topology.Primary, secondary.Id, secondary.Rect, out var applied))
            {
                _log.Info($"无接缝布局已生效：副屏 {secondary.Id} {secondary.Rect} → {applied}"
                    + "（主屏四条边的外侧不再属于任何显示器 → 光标碎片无处可画，位置内缩归零）。");
            }
        }
        catch (Exception ex)
        {
            _log.Error("应用无接缝布局失败（继续使用现有接缝防护）。", ex);
        }
    }

    public TakeoverState State => _state.State;

    /// <summary>最近一次进入接管失败的原因（成功进入或退出后清空）。</summary>
    public string? LastError { get; private set; }

    /// <summary>看门狗回调：重申光标裁剪。</summary>
    public void ReassertCursorClip() => _engine.ReassertCursorClip();

    /// <summary>光标硬约束回调（高频）：裁剪补齐 + 越界拉回。</summary>
    public void ContainCursor() => _engine.ContainCursor();

    public bool IsActive => _state.State == TakeoverState.TakeoverActive;

    public event EventHandler<TakeoverState>? StateChanged;

    /// <summary>当前副屏输入模式（锁定 = 光标在主屏）。</summary>
    public InputMode InputMode { get; private set; } = InputMode.Locked;

    public event EventHandler<InputMode>? InputModeChanged;

    /// <summary>过界手势：切换输入模式。解锁时挂起光标裁剪，锁定时立即恢复。</summary>
    public bool SetInputMode(InputMode mode)
    {
        if (InputMode == mode)
        {
            return false;
        }

        // 未进入接管时不允许解锁。
        if (mode == InputMode.Unlocked && !IsActive)
        {
            return false;
        }

        InputMode = mode;
        ApplyClipSuspension();
        _log.Info(mode == InputMode.Unlocked
            ? "过界手势：光标已解锁，可移入副屏。"
            : "过界手势：光标已裁回主屏。");
        InputModeChanged?.Invoke(this, mode);
        return true;
    }

    /// <summary>是否处于「编辑副屏布局」模式。</summary>
    public bool LayoutEditMode { get; private set; }

    /// <summary>布局编辑模式变化（宿主据此通知页面显示拖拽把手）。</summary>
    public event EventHandler<bool>? LayoutEditModeChanged;

    /// <summary>
    /// 进入 / 退出「编辑副屏布局」模式。
    ///
    /// 编辑副屏布局必须能操作副屏，而接管模式下光标被裁在主屏 → 编辑期间挂起裁剪。
    /// 这与「过界手势解锁」是两条独立的轴：谁在起作用就解锁，两者都不在才裁回。
    /// </summary>
    public bool SetLayoutEditMode(bool enabled)
    {
        if (LayoutEditMode == enabled)
        {
            return false;
        }

        LayoutEditMode = enabled;
        ApplyClipSuspension();
        _log.Info(enabled
            ? "进入布局编辑模式：光标已解锁，可在副屏上拖动卡片。"
            : "退出布局编辑模式：光标已裁回主屏。");
        LayoutEditModeChanged?.Invoke(this, enabled);
        return true;
    }

    /// <summary>光标是否应当被裁住（编辑模式与过界手势都要求解锁）。</summary>
    private void ApplyClipSuspension()
        => _engine.SetCursorClipSuspended(LayoutEditMode || InputMode == InputMode.Unlocked);

    /// <summary>托盘左键 / 快捷键：接管 ⇄ 正常。</summary>
    public async Task ToggleAsync()
    {
        // 按状态机而不是 IsActive 路由：降级态（副屏没了）下 IsActive=false，
        // 误走 EnterAsync 会把状态机打成 Normal 却继续上屏（状态与现实脱节）。
        if (_state.State == TakeoverState.Normal)
        {
            await EnterAsync();
        }
        else
        {
            await ExitAsync();
        }
    }

    public async Task<bool> EnterAsync()
    {
        await _transition.WaitAsync();
        try
        {
            return await EnterCoreAsync();
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task<bool> EnterCoreAsync()
    {
        // 只允许从正常模式进入：重复进入（如 --takeover 与自动接管同时触发）
        // 会把状态机从 Active 打回 Normal 却继续上屏——直接拒掉。
        if (_state.State != TakeoverState.Normal)
        {
            return false;
        }

        var secondary = _secondary.Current;
        if (secondary is null)
        {
            _log.Warn("未检测到副屏，接管未启动。");
            return false;
        }

        if (!_state.TryFire(TakeoverEvent.UserToggle))
        {
            return false;
        }

        // 先把副屏挪到「无接缝」位置：之后的容器定位 / 接缝带 / 裁剪矩形全按新矩形算。
        EnsureSeamFree();

        // 挪完要重新读一次副屏（矩形变了）。
        secondary = _secondary.Current;
        if (secondary is null)
        {
            _log.Warn("应用无接缝布局后副屏不可用，接管未启动。");
            _state.TryFire(TakeoverEvent.EmergencyReset);
            await SafeExitAsync();
            NotifyStateChanged();
            return false;
        }

        var context = BuildContext(secondary.Rect);
        try
        {
            await _engine.EnterTakeoverAsync(context);
            _watchdogTimer.Start(WatchdogInterval);
            _containmentTimer?.Start(ContainmentInterval);
            _guard.Start();

            // 引擎刚进场时裁剪是生效的；按当前状态恢复（编辑布局 / 过界手势解锁时不该裁）。
            ApplyClipSuspension();

            _log.Info($"接管已启用：副屏 {secondary.DisplayName}（{secondary.Rect}），光标裁剪至 {_topology.Primary}。");
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _log.Error("接管启动失败，已回退到正常模式。", ex);
            _state.TryFire(TakeoverEvent.EmergencyReset);
            await SafeExitAsync();
            NotifyStateChanged();
            return false;
        }

        _policy.RememberEntered();
        NotifyStateChanged();
        LastError = null;
        return true;
    }

    public async Task ExitAsync()
    {
        await _transition.WaitAsync();
        try
        {
            await ExitCoreAsync();
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task ExitCoreAsync()
    {
        if (_state.State == TakeoverState.Normal)
        {
            return;
        }

        if (!_state.TryFire(TakeoverEvent.UserToggle))
        {
            _state.TryFire(TakeoverEvent.EmergencyReset);
        }

        // 托盘切换退出 = 用户主动不想接管：记忆意图记 false（插回副屏不再自动接管）。
        _policy.RememberUserExit();
        await SafeExitAsync();
        NotifyStateChanged();
    }

    /// <summary>紧急恢复（Ctrl+Alt+M）：任何状态强制回正常模式。</summary>
    public async Task EmergencyResetAsync()
    {
        await _transition.WaitAsync();
        try
        {
            await EmergencyResetCoreAsync();
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task EmergencyResetCoreAsync()
    {
        if (_state.State == TakeoverState.Normal)
        {
            return;
        }

        _state.TryFire(TakeoverEvent.EmergencyReset);
        _policy.RememberUserExit();
        await SafeExitAsync();
        _log.Warn("已执行紧急恢复，回到正常模式。");
        NotifyStateChanged();
    }

    /// <summary>
    /// 副屏被拔除：<b>无条件清理</b>（撤容器、解锁光标、还原托管、停守卫），再把状态机归位。
    ///
    /// <para>为什么无条件（2026-11-29 残留修复）：以前先 <c>TryFire(DisplayLost)</c>，
    /// 事件被状态机拒绝就直接 return —— 什么都不清。拔屏瞬间 Windows 会把副屏上的容器搬到主屏，
    /// 隐藏不及时 / 状态机不认账时，仪表盘就残留在主屏上（用户实报 bug）。
    /// 副屏没了 = 屏幕上不该留任何东西，与状态机无关。</para>
    ///
    /// <para>记忆意图保持不变：被动断开不算「用户想退出」，插回时按意图自动恢复。</para>
    /// </summary>
    /// <returns>是否发生了 Active → Degraded 迁移（供上层决定要不要弹托盘提示）。</returns>
    public async Task<bool> HandleDisplayLostAsync()
    {
        await _transition.WaitAsync();
        try
        {
            return await HandleDisplayLostCoreAsync();
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task<bool> HandleDisplayLostCoreAsync()
    {
        await SafeExitAsync();
        var transitioned = _state.TryFire(TakeoverEvent.DisplayLost);
        if (transitioned)
        {
            _log.Warn("副屏断开，已进入降级模式（记忆接管意图，插回自动恢复）。");
        }

        NotifyStateChanged();
        return transitioned;
    }

    /// <summary>副屏恢复：重新走一遍进入流程。</summary>
    public async Task HandleDisplayRestoredAsync()
    {
        await _transition.WaitAsync();
        try
        {
            await HandleDisplayRestoredCoreAsync();
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task HandleDisplayRestoredCoreAsync()
    {
        if (_state.State != TakeoverState.TakeoverDegraded)
        {
            return;
        }

        var secondary = _secondary.Current;
        if (secondary is null)
        {
            return;
        }

        _state.TryFire(TakeoverEvent.DisplayRestored);
        EnsureSeamFree();

        var restored = _secondary.Current;
        if (restored is null)
        {
            _state.TryFire(TakeoverEvent.RecoveryFailed);
            NotifyStateChanged();
            return;
        }

        var context = BuildContext(restored.Rect);
        try
        {
            await _engine.EnterTakeoverAsync(context);
            _watchdogTimer.Start(WatchdogInterval);
            _containmentTimer?.Start(ContainmentInterval);
            _guard.Start();
            ApplyClipSuspension();
            _policy.RememberEntered();
            _log.Info("副屏已恢复，接管重新启用。");
        }
        catch (Exception ex)
        {
            _log.Error("副屏恢复后重新接管失败。", ex);
            _state.TryFire(TakeoverEvent.RecoveryFailed);
            await SafeExitAsync();
        }

        NotifyStateChanged();
    }

    /// <summary>
    /// 拓扑对账（热插拔 / 换主屏 / 改分辨率 / 电源恢复后的统一入口）：
    /// 比较前后快照 + 当前状态 + 自动接管策略，执行清理 / 迁移 / 自动接管。
    /// 决策在 <see cref="TopologyChangePlanner" />（纯逻辑，可单测）。
    /// </summary>
    public async Task<TopologyReconcileResult> ReconcileTopologyAsync(TopologySnapshot? before, TopologySnapshot after)
    {
        await _transition.WaitAsync();
        try
        {
            return await ReconcileTopologyCoreAsync(before, after);
        }
        finally
        {
            _transition.Release();
        }
    }

    private async Task<TopologyReconcileResult> ReconcileTopologyCoreAsync(TopologySnapshot? before, TopologySnapshot after)
    {
        var plan = TopologyChangePlanner.Plan(before, after, _state.State, _policy.ShouldAutoEnter);
        _log.Info($"拓扑对账：{plan.Reason}。");

        if (plan.ForceCleanup)
        {
            var degraded = await HandleDisplayLostCoreAsync();
            return new TopologyReconcileResult(plan, Success: true, Error: null, Degraded: degraded);
        }

        if (plan.Reconfigure)
        {
            return await ReconfigureTakeoverAsync(plan);
        }

        if (plan.TryAutoEnter)
        {
            if (_state.State == TakeoverState.TakeoverDegraded)
            {
                await HandleDisplayRestoredCoreAsync();
                return new TopologyReconcileResult(plan, IsActive, IsActive ? null : LastError, AutoEntered: IsActive);
            }

            var entered = await EnterCoreAsync();
            return new TopologyReconcileResult(plan, entered, entered ? null : LastError, AutoEntered: entered);
        }

        // 副屏回来了但不该接管：降级态收场回正常模式，别永远挂着。
        if (_state.State == TakeoverState.TakeoverDegraded)
        {
            _state.TryFire(TakeoverEvent.RecoveryFailed);
            _log.Info("副屏已恢复但不自动接管，回到正常模式。");
            NotifyStateChanged();
        }

        return new TopologyReconcileResult(plan, Success: true, Error: null);
    }

    /// <summary>接管迁移（换主屏 / 换副屏 / 改分辨率）：失败干净退出，不裸奔。</summary>
    private async Task<TopologyReconcileResult> ReconfigureTakeoverAsync(TopologyChangePlan plan)
    {
        var secondary = _secondary.Current;
        if (secondary is null)
        {
            // 迁移过程中副屏又没了：按断开处理。
            var degraded = await HandleDisplayLostAsync();
            return new TopologyReconcileResult(plan, Success: true, Error: null, Degraded: degraded);
        }

        EnsureSeamFree();

        var current = _secondary.Current ?? secondary;
        var context = BuildContext(current.Rect);
        try
        {
            await _engine.ReconfigureAsync(context);
            _log.Info($"接管已迁移到新拓扑：副屏 {current.DisplayName}（{current.Rect}），光标裁剪至 {_topology.Primary}。");
            return new TopologyReconcileResult(plan, Success: true, Error: null);
        }
        catch (Exception ex)
        {
            LastError = ex.Message;
            _log.Error("接管迁移失败，已回退到正常模式。", ex);
            _state.TryFire(TakeoverEvent.EmergencyReset);
            await SafeExitAsync();
            NotifyStateChanged();
            return new TopologyReconcileResult(plan, Success: false, Error: ex.Message);
        }
    }

    /// <summary>
    /// 组装接管上下文：带上全部显示器（含 DPI）与主屏 DPI。
    /// 引擎据此判断主屏哪条边与其它显示器相邻，并在那条边上按光标尺寸内缩裁剪矩形
    /// （根治「光标位图画到副屏上」，见 docs/design/13-cursor-boundary-and-layout.md）。
    /// </summary>
    private TakeoverContext BuildContext(ScreenRect secondary)
    {
        var screens = _topology.Screens;
        var monitors = screens
            .Select(s => new MonitorBounds(s.Rect, s.Dpi > 0 ? s.Dpi : CursorBoundary.DefaultDpi))
            .ToList();

        var primaryDpi = screens.FirstOrDefault(s => s.IsPrimary)?.Dpi ?? CursorBoundary.DefaultDpi;

        return new TakeoverContext(_topology.Primary, secondary, monitors, primaryDpi);
    }

    /// <summary>退出顺序（任一步失败不阻塞其余步骤）。</summary>
    private async Task SafeExitAsync()
    {
        // 退出接管前先关掉布局编辑模式（否则页面会一直停在编辑态、光标也不会裁回）。
        if (LayoutEditMode)
        {
            SetLayoutEditMode(false);
        }

        SetInputMode(InputMode.Locked);
        TryStep(() => _guard.Stop(), "停止窗口守卫");
        TryStep(() => _watchdogTimer.Stop(), "停止看门狗");
        TryStep(() => _containmentTimer?.Stop(), "停止光标硬约束");
        await TryStepAsync(() => _engine.ExitTakeoverAsync(), "撤下内容表面并解除光标裁剪");

        // 最后把显示布局还原成用户原本的样子（不写数据库 → 重启也会自己恢复）。
        TryStep(() => _arrangement.Restore(), "还原显示布局");
    }

    private void TryStep(Action action, string what)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Error($"{what}失败（继续执行后续步骤）。", ex);
        }
    }

    private async Task TryStepAsync(Func<Task> action, string what)
    {
        try
        {
            await action();
        }
        catch (Exception ex)
        {
            _log.Error($"{what}失败（继续执行后续步骤）。", ex);
        }
    }

    private void NotifyStateChanged() => StateChanged?.Invoke(this, _state.State);
}

/// <summary>拓扑对账的执行结果（供上层记日志 / 弹托盘提示）。</summary>
/// <param name="Plan">执行了的计划。</param>
/// <param name="Success">清理 / 迁移 / 自动接管是否成功。</param>
/// <param name="Error">失败原因（成功时为 null）。</param>
/// <param name="Degraded">是否发生了「接管中 → 副屏断开降级」（弹「已退出接管」提示用）。</param>
/// <param name="AutoEntered">是否自动接管成功（弹「已自动接管」提示用）。</param>
public sealed record TopologyReconcileResult(
    TopologyChangePlan Plan,
    bool Success,
    string? Error,
    bool Degraded = false,
    bool AutoEntered = false);
