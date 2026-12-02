namespace ScreenMate.Core.Diagnostics;

/// <summary>GDI 对象数的告警档位。</summary>
public enum GdiUsageLevel
{
    /// <summary>正常。</summary>
    Normal = 0,

    /// <summary>偏高：可能有句柄泄漏。</summary>
    Warn = 1,

    /// <summary>快打满：绘制相关功能随时可能失败。</summary>
    Critical = 2,
}

/// <summary>
/// GDI 对象数的告警策略（纯逻辑 → 可单测；App 层只负责取数与提示）。
///
/// <para><b>为什么需要</b>（2026-12-02 真机事故，docs/design/28）：
/// <c>GetIconInfo</c> 返回的位图没 <c>DeleteObject</c> → 每 200ms 漏 2 个 GDI 对象
/// → 17 分钟打满 10000 个 → 托盘右键菜单画不出来、托盘信息区变白板、进程崩掉。
/// 崩溃现场在日志里只剩几行 GDI 异常，看不出是泄漏 → 需要一个主动的计数监控。</para>
/// </summary>
public static class GdiUsagePolicy
{
    /// <summary>警告阈值：正常 WPF 应用只有几十~几百个。</summary>
    public const uint WarnThreshold = 1000;

    /// <summary>严重阈值：接近上限（默认 10000）时绘制随时可能失败。</summary>
    public const uint CriticalThreshold = 5000;

    /// <summary>同一档位两次告警之间的最小间隔。</summary>
    public static readonly TimeSpan AlertCooldown = TimeSpan.FromMinutes(10);

    /// <summary>按 GDI 对象数定档。</summary>
    public static GdiUsageLevel Classify(uint gdiObjects)
    {
        if (gdiObjects >= CriticalThreshold)
        {
            return GdiUsageLevel.Critical;
        }

        return gdiObjects >= WarnThreshold ? GdiUsageLevel.Warn : GdiUsageLevel.Normal;
    }

    /// <summary>
    /// 该不该为这一档位再告警一次（同一档位有冷却时间，避免刷屏）。
    /// </summary>
    /// <param name="level">当前档位。</param>
    /// <param name="lastAlertAt">上一次**同档位**告警的时刻。</param>
    /// <param name="now">当前时刻。</param>
    /// <param name="cooldown">冷却时间。</param>
    public static bool ShouldAlert(GdiUsageLevel level, DateTimeOffset lastAlertAt, DateTimeOffset now, TimeSpan cooldown)
    {
        if (level == GdiUsageLevel.Normal)
        {
            return false;
        }

        return now - lastAlertAt >= cooldown;
    }
}
