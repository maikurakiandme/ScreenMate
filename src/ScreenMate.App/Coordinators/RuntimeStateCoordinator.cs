using ScreenMate.App.Hosting;
using ScreenMate.App.Windows;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 页面运行时状态（docs/research/10）：把「容器可见性 + 系统休眠 / 锁屏 / 电池」合并成
/// 推给仪表盘的两个事件：
/// <list type="bullet">
/// <item><c>visibilityChanged</c>：页面不可见时暂停托管定时器、动画预算与光效（页面侧已接好）；</item>
/// <item><c>powerState { onBattery }</c>：电池供电时页面把动画预算减半（不落盘，接回电源恢复）。</item>
/// </list>
/// 容器每次重建（渲染失败恢复 / 换窗口）都要重新 <see cref="AttachContainer" />。
/// </summary>
public sealed class RuntimeStateCoordinator : IDisposable
{
    private readonly Func<DashboardHost?> _dashboard;
    private readonly IAppLog _log;
    private readonly SystemStateWatcher _watcher;
    private bool _containerVisible;
    private bool _lastEffectiveVisible;
    private bool _hasSentVisibility;
    private bool _lastOnBattery;
    private bool _hasSentPower;

    public RuntimeStateCoordinator(Func<DashboardHost?> dashboard, IAppLog log)
    {
        _dashboard = dashboard;
        _log = log;

        _watcher = new SystemStateWatcher();
        _watcher.SuspendedChanged += (_, _) => PublishVisibility();
        _watcher.SessionLockedChanged += (_, _) => PublishVisibility();
        _watcher.PowerLineChanged += (_, onBattery) => PushPower(onBattery);
    }

    /// <summary>页面此刻应不应该跑（容器可见 且 未休眠 且 未锁屏）。</summary>
    public bool EffectiveVisible => _containerVisible && !_watcher.Suspended && !_watcher.SessionLocked;

    /// <summary>把容器窗口的显隐事件接进来（窗口重建后要重新调一次）。</summary>
    public void AttachContainer(ScreenContainerWindow window)
        => window.SurfaceVisibilityChanged += (_, visible) => SetContainerVisible(visible);

    public void SetContainerVisible(bool visible)
    {
        if (_containerVisible == visible)
        {
            return;
        }

        _containerVisible = visible;
        PublishVisibility();
    }

    /// <summary>页面就绪 / 重新导航后补发当前状态（页面可能错过了早先的事件）。</summary>
    public void Resend()
    {
        _hasSentVisibility = false;
        _hasSentPower = false;
        PublishVisibility();
        PushPower(_watcher.OnBattery);
    }

    public void Dispose() => _watcher.Dispose();

    private void PublishVisibility()
    {
        var visible = EffectiveVisible;
        if (_hasSentVisibility && visible == _lastEffectiveVisible)
        {
            return;
        }

        _hasSentVisibility = true;
        _lastEffectiveVisible = visible;
        _dashboard()?.SendEvent("visibilityChanged", visible);
        _log.Info(visible ? "仪表盘可见：恢复定时器与动画。" : "仪表盘隐藏：暂停定时器、动画与光效。");
    }

    private void PushPower(bool onBattery)
    {
        if (_hasSentPower && onBattery == _lastOnBattery)
        {
            return;
        }

        _hasSentPower = true;
        _lastOnBattery = onBattery;
        _dashboard()?.SendEvent("powerState", new { onBattery });
        _log.Info(onBattery ? "电源状态：电池供电（动画预算减半）。" : "电源状态：接通电源。");
    }
}
