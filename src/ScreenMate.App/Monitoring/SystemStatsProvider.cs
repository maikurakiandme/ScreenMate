using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Monitoring;

namespace ScreenMate.App.Monitoring;

/// <summary>
/// 系统状态快照的对外入口：后台采样 + 内存缓存 + 线程安全读取。
///
/// <para>为什么后台采样：采样要跑 PDH / DXGI / nvidia-smi / WMI，几十到几百毫秒，
/// 绝不能压在数据桥的调用线程（UI 线程）上 → 插件拿到的是<b>上一次</b>的快照，
/// 立刻返回，不卡界面。</para>
///
/// <para>为什么按需采样而不是常驻定时器：没人看的时候不该白烧 CPU。
/// 插件每 N 秒调一次桥，快照超过 <see cref="MaxAge"/> 就触发一次后台采样；
/// 没人调用 → 一分钱 CPU 都不花。</para>
/// </summary>
public sealed class SystemStatsProvider : IDisposable
{
    /// <summary>快照的最长有效期：超过就触发一次新采样。</summary>
    private static readonly TimeSpan MaxAge = TimeSpan.FromMilliseconds(800);

    private readonly SystemStatsSampler _sampler;
    private readonly IAppLog _log;
    private SystemSnapshot _current = SystemSnapshot.Empty;
    private int _sampling;
    private bool _disposed;

    public SystemStatsProvider(IAppLog log)
    {
        _log = log;
        _sampler = new SystemStatsSampler();
    }

    /// <summary>当前快照（可能是空的，表示还没采过）。</summary>
    public SystemSnapshot Current => Volatile.Read(ref _current);

    /// <summary>取快照：够新就直接返回旧值并触发后台采样。</summary>
    public SystemSnapshot GetSnapshot()
    {
        var current = Volatile.Read(ref _current);
        if (current.SampledAt != DateTimeOffset.MinValue && DateTimeOffset.UtcNow - current.SampledAt < MaxAge)
        {
            return current;
        }

        TriggerSample();
        return current;
    }

    /// <summary>预热：应用启动时先采一次，插件加载时就有数据可显示。</summary>
    public void Warmup() => TriggerSample();

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _sampler.Dispose();
    }

    private void TriggerSample()
    {
        if (_disposed || Interlocked.CompareExchange(ref _sampling, 1, 0) != 0)
        {
            return;
        }

        _ = Task.Run(() =>
        {
            try
            {
                var snapshot = _sampler.Sample();
                Volatile.Write(ref _current, snapshot);
            }
            catch (Exception ex)
            {
                // 后台任务必须兜异常：未观察的 Task 异常会被静默吞掉。
                _log.Error("系统状态采样失败。", ex);
            }
            finally
            {
                Interlocked.Exchange(ref _sampling, 0);
            }
        });
    }
}
