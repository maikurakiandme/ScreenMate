using ScreenMate.Core.Display;
using ScreenMate.Core.Diagnostics;

namespace ScreenMate.Core.Takeover;

/// <summary>
/// 窗口守卫的运行器：持有周期定时器，到点扫描一次并搬移越界窗口。
/// </summary>
public sealed class WindowGuardRunner : ITakeoverWindowGuard
{
    public static readonly TimeSpan DefaultInterval = TimeSpan.FromMilliseconds(500);

    private readonly WindowGuard _guard;
    private readonly IPeriodicTimer _timer;
    private readonly IAppLog _log;

    public WindowGuardRunner(WindowGuard guard, IAppLog log, TimeSpan? interval = null)
    {
        _guard = guard;
        _log = log;
        Interval = interval ?? DefaultInterval;
        _timer = new SystemPeriodicTimer(() => Sweep());
    }

    public TimeSpan Interval { get; }

    public void Start() => _timer.Start(Interval);

    public void Stop() => _timer.Stop();

    /// <summary>手动扫描一次（供测试与「立即整理窗口」用）。</summary>
    public int Sweep()
    {
        try
        {
            return _guard.Sweep();
        }
        catch (Exception ex)
        {
            _log.Error("窗口守卫扫描失败。", ex);
            return 0;
        }
    }
}
