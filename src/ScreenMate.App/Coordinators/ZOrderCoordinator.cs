using ScreenMate.App.Windows;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// z 序守护（2026-12-13 从组合根抽出来）：容器被别的窗口盖住 → 重新置顶。
/// 定时器线程跑，只读缓存的 HWND 与矩形，<b>不碰 WPF 属性</b>
/// （否则「调用线程无法访问此对象」）。
/// </summary>
public sealed class ZOrderCoordinator : IDisposable
{
    private static readonly TimeSpan DefaultPeriod = TimeSpan.FromSeconds(3);

    private readonly Func<TakeoverController?> _controller;
    private readonly Func<ScreenContainerWindow?> _container;
    private readonly IAppLog _log;
    private readonly System.Threading.Timer _timer;

    /// <param name="controller">接管控制器（只在接管中守护）。</param>
    /// <param name="container">副屏容器（置顶目标）。</param>
    /// <param name="log">日志。</param>
    /// <param name="period">守护间隔（默认 3s 一次，只在真被盖住时才动作）。</param>
    public ZOrderCoordinator(
        Func<TakeoverController?> controller,
        Func<ScreenContainerWindow?> container,
        IAppLog log,
        TimeSpan? period = null)
    {
        _controller = controller;
        _container = container;
        _log = log;

        var interval = period ?? DefaultPeriod;
        _timer = new System.Threading.Timer(_ => EnsureTopmost(), null, interval, interval);
    }

    /// <summary>检查一次并按需重新置顶（定时器回调与手动触发共用）。</summary>
    public void EnsureTopmost()
    {
        try
        {
            if (_controller()?.IsActive != true)
            {
                return;
            }

            var raised = _container()?.EnsureTopmost() == true;
            if (raised)
            {
                _log.Info("副屏容器被其他窗口盖住，已重新置顶。");
            }
        }
        catch (Exception ex)
        {
            _log.Error("z 序守护失败。", ex);
        }
    }

    public void Dispose() => _timer.Dispose();
}
