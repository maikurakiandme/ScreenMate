using System.Windows.Threading;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 拓扑变化的接线层（2026-12-04 从组合根抽出来）。
///
/// <para><b>决策不在这里</b>：要做什么由 Core 的 <see cref="TopologyChangePlanner"/> 决定，
/// 执行由 <see cref="TakeoverController.ReconcileTopologyAsync"/> 完成（两者都有单测）。
/// 这里只负责三件 App 层的事：事件去抖、托盘提示、补回开发预览窗。</para>
///
/// <para><b>为什么值得抽</b>：拓扑这块同时涉及「事件订阅 + 去抖定时器 + 快照维护 + 电源恢复 +
/// 开发预览补偿」，以前散在 1800 行的组合根里，改一处要通读全文。</para>
/// </summary>
public sealed class TopologyCoordinator
{
    private readonly SimulatedDisplayTopology _topology;
    private readonly Func<TakeoverController?> _controller;
    private readonly ISecondaryScreenProvider? _secondary;
    private readonly IAppLog _log;
    private readonly Action<string> _notify;
    private readonly Action<Func<Task>, string> _runInBackground;
    private readonly Action _reapplyContainerPlacement;
    private readonly Action _reassertCursorClip;
    private readonly Action _raiseHostedApp;
    private readonly Func<Task> _restoreDevPreview;

    /// <summary>上次对账时的快照（null = 还没对过账）。</summary>
    private TopologySnapshot? _lastSnapshot;

    /// <summary>
    /// 抑制拓扑对账的截止时间。
    ///
    /// <para><b>为什么需要</b>（docs/design/37）：应用 / 还原「无接缝布局」本身会触发
    /// <c>WM_DISPLAYCHANGE</c> → 拓扑变化事件 → 对账。若不抑制，对账会把我们自己刚做的
    /// 布局变化当成「用户改了显示设置」，可能触发迁移甚至按记忆意图**自动重新接管**
    /// （用户刚手动退出接管就被拉回来）。</para>
    /// </summary>
    private DateTimeOffset _suppressUntil = DateTimeOffset.MinValue;

    /// <summary>在 <paramref name="duration"/> 时间内忽略拓扑变化事件。</summary>
    public void SuppressFor(TimeSpan duration)
        => _suppressUntil = DateTimeOffset.UtcNow + duration;

    private bool IsSuppressed => DateTimeOffset.UtcNow < _suppressUntil;

    /// <summary>拓扑变化去抖：dock 插拔会连发多次事件，等枚举稳定再对账。</summary>
    private DispatcherTimer? _debounce;

    public TopologyCoordinator(
        SimulatedDisplayTopology topology,
        Func<TakeoverController?> controller,
        ISecondaryScreenProvider? secondary,
        IAppLog log,
        Action<string> notify,
        Action<Func<Task>, string> runInBackground,
        Action reapplyContainerPlacement,
        Action reassertCursorClip,
        Action raiseHostedApp,
        Func<Task> restoreDevPreview)
    {
        _topology = topology;
        _controller = controller;
        _secondary = secondary;
        _log = log;
        _notify = notify;
        _runInBackground = runInBackground;
        _reapplyContainerPlacement = reapplyContainerPlacement;
        _reassertCursorClip = reassertCursorClip;
        _raiseHostedApp = raiseHostedApp;
        _restoreDevPreview = restoreDevPreview;
    }

    /// <summary>开发预览窗是否在展示（被「无条件清理」撤掉后要补回来）。</summary>
    public bool DevPreviewShown { get; set; }

    /// <summary>拓扑变化事件处理（订阅在 <c>IDisplayTopology.Changed</c> 上）。</summary>
    public void OnTopologyChanged(object? sender, EventArgs e)
    {
        if (IsSuppressed)
        {
            _log.Info($"显示器拓扑变化（无接缝布局引发，抑制对账）：主屏 {_topology.Primary}；"
                + $"副屏 {string.Join(" / ", _topology.SecondaryScreens)}。");
            return;
        }

        _log.Info($"显示器拓扑变化：主屏 {_topology.Primary}；副屏 {string.Join(" / ", _topology.SecondaryScreens)}。");

        // 副屏没了 → 立即对账（残留要抢在 Windows 把副屏窗口搬到主屏之前撤掉）；
        // 其它变化（插屏 / 换主屏 / 改分辨率）→ 去抖 400ms：dock 插拔会连发多次拓扑事件，等枚举稳定。
        if (_secondary?.Current is null)
        {
            _debounce?.Stop();
            _runInBackground(() => ReconcileAsync("副屏断开"), "拓扑对账（副屏断开）");
            return;
        }

        _debounce ??= CreateDebounce();
        _debounce.Stop();
        _debounce.Start();
    }

    /// <summary>拓扑变化去抖定时器（400ms 内的连续事件合并成一次对账）。</summary>
    private DispatcherTimer CreateDebounce()
    {
        var timer = new DispatcherTimer
        {
            Interval = TimeSpan.FromMilliseconds(400),
        };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _runInBackground(() => ReconcileAsync("拓扑变化"), "拓扑对账");
        };
        return timer;
    }

    /// <summary>
    /// 拓扑对账（热插拔 / 换主屏 / 改分辨率 / 电源恢复 / 启动的统一入口）。
    /// </summary>
    public async Task ReconcileAsync(string trigger)
    {
        var controller = _controller();
        if (controller is null)
        {
            return;
        }

        var before = _lastSnapshot;
        var after = TopologySnapshot.Capture(_topology, _secondary);
        _lastSnapshot = after;

        var result = await controller.ReconcileTopologyAsync(before, after);
        _log.Info($"拓扑对账完成（{trigger}）：{result.Plan.Reason}"
            + (result.Success ? "。" : $"，失败：{result.Error}"));

        if (result.Degraded)
        {
            _notify("副屏已断开，接管已退出。插回后按设置自动恢复。");
        }
        else if (result.AutoEntered)
        {
            _notify("已自动接管副屏。");
        }
        else if (!result.Success)
        {
            _notify($"显示器拓扑变化，接管已退出：{result.Error}");
        }

        // --dev-preview 的预览窗会被「无条件清理」撤掉，这里补回来（开发工具，非用户路径）。
        if (DevPreviewShown && result.Plan.ForceCleanup)
        {
            _runInBackground(_restoreDevPreview, "恢复开发预览窗口");
        }
    }

    /// <summary>息屏/睡眠恢复：重新定位容器并重申光标裁剪。</summary>
    public void HandlePowerResumed()
    {
        _log.Info("系统从息屏/睡眠恢复，重新定位副屏容器。");
        _topology.Refresh();
        _reapplyContainerPlacement();
        _reassertCursorClip();

        // 容器重新置顶会盖住宿主窗口，需要把它再提一次。
        _raiseHostedApp();
    }
}
