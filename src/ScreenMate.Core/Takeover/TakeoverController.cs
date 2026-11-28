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
    private readonly IAppLog _log;

    public TakeoverController(
        IDisplayTopology topology,
        IDisplayEngine engine,
        IPeriodicTimer watchdogTimer,
        ITakeoverWindowGuard guard,
        IAppLog log,
        ISecondaryScreenProvider? secondary = null,
        IPeriodicTimer? containmentTimer = null)
    {
        _topology = topology;
        _secondary = secondary ?? new SecondaryScreenProvider(topology);
        _engine = engine;
        _watchdogTimer = watchdogTimer;
        _guard = guard;
        _log = log;
        _containmentTimer = containmentTimer;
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
        if (IsActive)
        {
            await ExitAsync();
        }
        else
        {
            await EnterAsync();
        }
    }

    public async Task<bool> EnterAsync()
    {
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

        var context = BuildContext(secondary.Rect);
        try
        {
            await _engine.EnterTakeoverAsync(context);
            _watchdogTimer.Start(WatchdogInterval);
            _containmentTimer?.Start(ContainmentInterval);
            _guard.Start();

            // 引擎刚进场时裁剪是生效的；按当前状态恢复（编辑布局 / 过界手势解锁时不该裁）。
            ApplyClipSuspension();

            _log.Info($"接管已启用：副屏 {secondary.DisplayName}（{secondary.Rect}），光标裁剪至 {_topology.Primary}（相邻边按光标尺寸内缩，见 docs/design/13）。");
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

        NotifyStateChanged();
        LastError = null;
        return true;
    }

    public async Task ExitAsync()
    {
        if (_state.State == TakeoverState.Normal)
        {
            return;
        }

        if (!_state.TryFire(TakeoverEvent.UserToggle))
        {
            _state.TryFire(TakeoverEvent.EmergencyReset);
        }

        await SafeExitAsync();
        NotifyStateChanged();
    }

    /// <summary>紧急恢复（Ctrl+Alt+M）：任何状态强制回正常模式。</summary>
    public async Task EmergencyResetAsync()
    {
        if (_state.State == TakeoverState.Normal)
        {
            return;
        }

        _state.TryFire(TakeoverEvent.EmergencyReset);
        await SafeExitAsync();
        _log.Warn("已执行紧急恢复，回到正常模式。");
        NotifyStateChanged();
    }

    /// <summary>副屏被拔除：进入降级态，释放裁剪并撤下容器。</summary>
    public async Task HandleDisplayLostAsync()
    {
        if (!_state.TryFire(TakeoverEvent.DisplayLost))
        {
            return;
        }

        await SafeExitAsync();
        _log.Warn("副屏断开，已进入降级模式。");
        NotifyStateChanged();
    }

    /// <summary>副屏恢复：重新走一遍进入流程。</summary>
    public async Task HandleDisplayRestoredAsync()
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
        var context = BuildContext(secondary.Rect);
        try
        {
            await _engine.EnterTakeoverAsync(context);
            _watchdogTimer.Start(WatchdogInterval);
            _containmentTimer?.Start(ContainmentInterval);
            _guard.Start();
            ApplyClipSuspension();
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
    /// 组装接管上下文：带上全部显示器（含 DPI）与主屏 DPI。
    /// 引擎据此判断主屏哪条边与其它显示器相邻，并在那条边上按光标尺寸内缩裁剪矩形
    /// （根治「光标位图画到副屏上」，见 docs/design/13-cursor-boundary-and-layout.md）。
    /// </summary>
    private TakeoverContext BuildContext(ScreenRect secondary)
    {
        var screens = _topology.Screens;
        var monitors = screens
            .Select(s => new MonitorBounds(s.Rect, s.Dpi > 0 ? s.Dpi : CursorConfinement.DefaultDpi))
            .ToList();

        var primaryDpi = screens.FirstOrDefault(s => s.IsPrimary)?.Dpi ?? CursorConfinement.DefaultDpi;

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
