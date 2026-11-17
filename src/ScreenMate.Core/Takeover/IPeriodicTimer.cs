namespace ScreenMate.Core.Takeover;

/// <summary>可启动/停止的周期定时器（看门狗、窗口扫描用；抽象出来便于单测）。</summary>
public interface IPeriodicTimer : IDisposable
{
    void Start(TimeSpan interval);

    void Stop();
}

/// <summary>基于 System.Threading.Timer 的实现（回调在工作线程）。</summary>
public sealed class SystemPeriodicTimer(Action callback) : IPeriodicTimer
{
    private readonly Lock _gate = new();
    private System.Threading.Timer? _timer;

    public void Start(TimeSpan interval)
    {
        lock (_gate)
        {
            _timer ??= new System.Threading.Timer(_ => callback(), null, Timeout.Infinite, Timeout.Infinite);
            _timer.Change(interval, interval);
        }
    }

    public void Stop()
    {
        lock (_gate)
        {
            _timer?.Change(Timeout.Infinite, Timeout.Infinite);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
        }
    }
}
