namespace ScreenMate.Core.Diagnostics;

/// <summary>
/// 未处理异常的「提醒节流」：同一类错误在一个窗口期内只弹一次托盘提示，
/// 重复出现只计数，窗口期结束时随下一次提醒汇总。
///
/// <para><b>为什么需要</b>（2026-12-02 真机事故）：WPF 渲染目标死掉后，
/// **每一条窗口消息**（移动、显示、z 序守护每 3 秒的 SetWindowPos）都会抛同一个
/// <c>OutOfMemoryException</c> → 全局异常处理器每次都弹托盘 → 用户被几十条
/// 「出现了一个未处理的错误」轰炸。日志同样被几十份完整堆栈刷屏。
/// 错误本身要记，但**同一个错误不该连环弹</b>。</para>
/// </summary>
public sealed class ErrorAlertThrottle
{
    private readonly TimeSpan _window;

    private string? _currentKey;
    private DateTimeOffset _windowEnd;
    private int _suppressedSinceLastAlert;

    /// <param name="window">同一错误的提醒冷却窗口；窗口内重复出现只计数不提醒。</param>
    public ErrorAlertThrottle(TimeSpan window)
    {
        if (window <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(window), "冷却窗口必须为正。");
        }

        _window = window;
    }

    /// <summary>登记一次错误，决定要不要提醒。</summary>
    /// <param name="key">错误指纹（同类错误必须稳定相同，见 <see cref="KeyOf" />）。</param>
    /// <param name="now">当前时间。</param>
    public Decision Register(string key, DateTimeOffset now)
    {
        if (string.IsNullOrEmpty(key))
        {
            throw new ArgumentException("错误指纹不能为空。", nameof(key));
        }

        // 新错误，或冷却窗口已过 → 开新爆发段，提醒。
        if (!string.Equals(key, _currentKey, StringComparison.Ordinal) || now >= _windowEnd)
        {
            var suppressed = string.Equals(key, _currentKey, StringComparison.Ordinal)
                ? _suppressedSinceLastAlert
                : 0;

            _currentKey = key;
            _windowEnd = now + _window;
            _suppressedSinceLastAlert = 0;
            return new Decision(ShouldAlert: true, IsNewBurst: true, SuppressedSinceLastAlert: suppressed);
        }

        // 窗口内重复 → 抑制，只计数。
        _suppressedSinceLastAlert++;
        return new Decision(ShouldAlert: false, IsNewBurst: false, SuppressedSinceLastAlert: 0);
    }

    /// <summary>
    /// 错误指纹：类型 + 抛出点（堆栈首帧）。同一处反复抛的错误指纹相同；
    /// 不同来源的错误各自有各自的提醒额度。
    /// </summary>
    public static string KeyOf(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        var stack = exception.StackTrace;
        var firstFrame = stack?.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? string.Empty;
        return $"{exception.GetType().FullName}|{firstFrame}";
    }

    /// <param name="ShouldAlert">这次要不要提醒（弹托盘）。</param>
    /// <param name="IsNewBurst">是不是一段新的爆发（用来决定要不要记完整日志）。</param>
    /// <param name="SuppressedSinceLastAlert">上次提醒以来被抑制的次数（随本次提醒一起汇总）。</param>
    public readonly record struct Decision(bool ShouldAlert, bool IsNewBurst, int SuppressedSinceLastAlert);
}
