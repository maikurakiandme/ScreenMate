using System.Threading;
using ScreenMate.Content.Hosting;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 托管模式的接线层协调器（2026-12-12 完全重做）：
/// 把托管应用「钉」在副屏上 —— 定时巡查，不在副屏的窗口挪回去（<strong>含之后新开的</strong>）；
/// 取消托管时把它们挪回主屏。
///
/// <para><b>与接管模式互斥</b>（用户确认）：托管模式下副屏只显示托管应用（无挂件 / 壁纸），
/// 不建容器、不裁光标、不置顶、不豁免窗口守卫 —— 旧版「托管失效 + 托盘无响应」就是
/// 托管窗口与容器抢 z 序抢出来的，互搏的机制在这里根本不存在。</para>
///
/// <para>选择与目标矩形的计算在 <see cref="HostedAppPlanner" />（纯逻辑，有单测）；
/// 这里只做定时与 Win32 搬运编排。</para>
/// </summary>
public sealed class HostedAppsCoordinator : IDisposable
{
    /// <summary>巡查间隔（秒）：新窗口落地的最坏时延；窗口摆放不是高频路径，1 秒足够。</summary>
    private static readonly TimeSpan TickInterval = TimeSpan.FromSeconds(1);

    private readonly IHostedWindowService _windows;
    private readonly Func<DisplayInfo?> _secondary;
    private readonly Func<ScreenRect> _primary;
    private readonly Func<HostedAppSettings> _settings;
    private readonly Action<string>? _log;
    private readonly object _gate = new();
    private Timer? _timer;

    /// <param name="windows">窗口枚举与搬运。</param>
    /// <param name="secondary">当前副屏（null = 没插）。</param>
    /// <param name="primary">主屏矩形。</param>
    /// <param name="settings">托管设置（进程名列表是活的）。</param>
    /// <param name="log">日志。</param>
    public HostedAppsCoordinator(
        IHostedWindowService windows,
        Func<DisplayInfo?> secondary,
        Func<ScreenRect> primary,
        Func<HostedAppSettings> settings,
        Action<string>? log = null)
    {
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
        _secondary = secondary ?? throw new ArgumentNullException(nameof(secondary));
        _primary = primary ?? throw new ArgumentNullException(nameof(primary));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _log = log;
    }

    /// <summary>托管模式是否开着。</summary>
    public bool IsActive { get; private set; }

    /// <summary>
    /// 进入托管模式：立即把托管应用挪到副屏，之后持续维持（新窗口也收进去）。
    /// 没有托管应用时照常进入（之后加应用立即生效）。
    /// </summary>
    public void Start()
    {
        lock (_gate)
        {
            if (IsActive)
            {
                return;
            }

            IsActive = true;
            _timer = new Timer(_ => SafeTick(), null, TimeSpan.Zero, TickInterval);
            _log?.Invoke("托管模式已开启。");
        }
    }

    /// <summary>
    /// 退出托管模式：把托管应用的窗口全部挪回主屏（「正常回到第一屏」），停止维持。
    /// </summary>
    public void Stop()
    {
        lock (_gate)
        {
            if (!IsActive)
            {
                return;
            }

            IsActive = false;
            _timer?.Dispose();
            _timer = null;
        }

        try
        {
            var secondary = _secondary();
            var primary = _primary();
            var names = _settings().ProcessNames;
            foreach (var window in HostedAppPlanner.SelectWindows(_windows.Enumerate(), names))
            {
                var from = secondary is not null && HostedAppPlanner.IsOnScreen(window.Rect, secondary.Rect)
                    ? secondary.Rect
                    : primary;
                _windows.Move(window.Handle, HostedAppPlanner.ComputeTarget(window.Rect, from, primary));
            }

            _log?.Invoke("托管模式已关闭，托管应用已回到主屏。");
        }
        catch (Exception ex)
        {
            _log?.Invoke($"退出托管时还原窗口失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 从托管列表移除一个应用：它的窗口立刻回主屏（「取消应用托管后，它就正常回到第一屏」）。
    /// </summary>
    public void ReturnAppToPrimary(string processName)
    {
        try
        {
            var secondary = _secondary();
            var primary = _primary();
            foreach (var window in HostedAppPlanner.SelectWindows(_windows.Enumerate(), new[] { processName }))
            {
                var from = secondary is not null && HostedAppPlanner.IsOnScreen(window.Rect, secondary.Rect)
                    ? secondary.Rect
                    : primary;
                _windows.Move(window.Handle, HostedAppPlanner.ComputeTarget(window.Rect, from, primary));
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"把「{processName}」挪回主屏失败：{ex.Message}");
        }
    }

    /// <summary>巡查一轮：托管应用的可见窗口不在副屏上就挪过去。</summary>
    private void SafeTick()
    {
        try
        {
            var secondary = _secondary();
            if (secondary is null)
            {
                return;
            }

            var primary = _primary();
            var names = _settings().ProcessNames;
            foreach (var window in HostedAppPlanner.SelectWindows(_windows.Enumerate(), names))
            {
                if (HostedAppPlanner.IsOnScreen(window.Rect, secondary.Rect))
                {
                    continue;
                }

                _windows.Move(window.Handle, HostedAppPlanner.ComputeTarget(window.Rect, primary, secondary.Rect));
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"托管巡查失败：{ex.Message}");
        }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            IsActive = false;
            _timer?.Dispose();
            _timer = null;
        }
    }
}
