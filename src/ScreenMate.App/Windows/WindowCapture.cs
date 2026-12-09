namespace ScreenMate.App.Windows;

/// <summary>
/// 抓当前前台窗口（进程名 + 标题）。
///
/// <para>从组合根里搬出来：这是 Win32 关注点，不该待在 App.xaml.cs 里
/// （组合根只做装配，见 docs/design/32）。</para>
/// </summary>
public static class WindowCapture
{
    /// <summary>
    /// 抓当前前台窗口。
    /// </summary>
    /// <param name="log">出问题时记一条日志（可选）。</param>
    /// <returns>前台窗口信息；没有前台窗口或出错返回 null。</returns>
    public static (string ProcessName, string Title)? Foreground(Action<string>? log = null)
    {
        try
        {
            var foreground = new ScreenMate.App.Interop.Win32HostedWindowService().GetForeground();
            if (foreground is null || string.IsNullOrWhiteSpace(foreground.Value.ProcessName))
            {
                return null;
            }

            return (foreground.Value.ProcessName, foreground.Value.Title);
        }
        catch (Exception ex)
        {
            log?.Invoke($"捕获前台窗口失败：{ex.Message}");
            return null;
        }
    }
}
