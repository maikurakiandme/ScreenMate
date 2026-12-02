using System;
using System.Threading;
using ScreenMate.App.Interop;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// GDI 对象数看门狗：定期检查进程的 GDI 对象数，接近上限就告警。
///
/// <para><b>为什么需要</b>（2026-12-02 真机事故，docs/design/28）：
/// <c>GetIconInfo</c> 返回的两张位图没 <c>DeleteObject</c> → 每 200ms 漏 2 个 GDI 对象
/// → 约 17 分钟打满 10000 个 → 托盘右键菜单画不出来、托盘信息区变白板、进程崩掉。
/// 崩溃现场在日志里只有几行 GDI 异常，**看不出是泄漏**。
/// 这个看门狗把「GDI 对象数异常增长」变成一条明确的日志 + 一次托盘提示 ——
/// 同样的事故下次能一眼定位，而不是靠猜。</para>
///
/// <para>纯计数 + 阈值判定，不做任何清理（别人的 GDI 对象我们也没法清）。</para>
/// </summary>
internal sealed class GdiUsageWatcher : IDisposable
{
    /// <summary>检查间隔（秒）。</summary>
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    /// <summary>告警阈值：超过这个数就说明有东西在漏（正常 WPF 应用只有几十~几百）。</summary>
    private const uint WarnThreshold = 1000;

    /// <summary>严重阈值：快打满了，必须让人知道。</</summary>
    private const uint CriticalThreshold = 5000;

    /// <summary>同一档位的告警间隔（分钟）——避免刷屏。</summary>
    private static readonly TimeSpan AlertCooldown = TimeSpan.FromMinutes(10);

    private readonly Action<string>? _log;
    private readonly Action<string>? _notify;
    private readonly Timer _timer;
    private DateTime _lastWarn = DateTime.MinValue;
    private DateTime _lastCritical = DateTime.MinValue;
    private bool _disposed;

    /// <param name="log">日志回调（记一行告警）。</param>
    /// <param name="notify">托盘提示回调（可空；用于在界面上告诉用户）。</param>
    public GdiUsageWatcher(Action<string>? log, Action<string>? notify)
    {
        _log = log;
        _notify = notify;
        _timer = new Timer(_ => Check(), null, Interval, Interval);
    }

    private void Check()
    {
        if (_disposed)
        {
            return;
        }

        try
        {
            var gdi = GdiUsage.GdiObjects();
            var user = GdiUsage.UserObjects();

            if (gdi >= CriticalThreshold)
            {
                if (DateTime.UtcNow - _lastCritical >= AlertCooldown)
                {
                    _lastCritical = DateTime.UtcNow;
                    _log?.Invoke(
                        $"GDI 对象数 {gdi}（上限 {GdiUsage.DefaultQuota}，USER {user}）→ 疑似句柄泄漏，"
                        + "绘制相关功能（托盘菜单 / 窗口渲染）可能开始失败。");
                    _notify?.Invoke(
                        $"GDI 对象数已达 {gdi}（上限 {GdiUsage.DefaultQuota}），疑似资源泄漏；"
                        + "托盘菜单与界面可能异常，请重启 ScreenMate。");
                }

                return;
            }

            if (gdi >= WarnThreshold && DateTime.UtcNow - _lastWarn >= AlertCooldown)
            {
                _lastWarn = DateTime.UtcNow;
                _log?.Invoke($"GDI 对象数 {gdi}（USER {user}）偏高，持续增长说明有句柄泄漏。");
            }
        }
        catch (Exception ex)
        {
            _log?.Invoke($"检查 GDI 对象数失败：{ex.Message}");
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _timer.Dispose();
    }
}
