using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.Content.Hosting;

/// <summary>一个候选托管窗口（来自窗口枚举，已带上进程名与标题）。</summary>
public readonly record struct HostedWindowCandidate(
    nint Handle,
    string ProcessName,
    string Title,
    ScreenRect Rect,
    bool IsVisible,
    bool IsMinimized);

/// <summary>窗口枚举与搬运的抽象（Win32 实现见 App/Interop/Win32HostedWindowService）。</summary>
public interface IHostedWindowService
{
    /// <summary>枚举所有顶层窗口（含进程名与标题）。</summary>
    IReadOnlyList<HostedWindowCandidate> Enumerate();

    /// <summary>把窗口移动到目标矩形（保持当前 z 序不变；最大化的窗口只挪位置、由系统重新铺满目标屏）。</summary>
    void Move(nint handle, ScreenRect target);
}

/// <summary>
/// 托管应用的<strong>纯逻辑</strong>（2026-12-12 完全重做）：选窗（按应用）与目标矩形。
///
/// <para><b>语义（用户设想）</b>：托管模式 = 让目标应用「自然记住自己打开在副屏」——
/// 托管模式开启期间，被选应用的<strong>所有窗口（含之后新开的）</strong>都在副屏上；
/// 取消托管后回主屏。托管模式下副屏只显示这些应用（不显示挂件 / 壁纸），与接管模式互斥。</para>
///
/// <para><b>与旧版的本质区别</b>：旧版是接管模式的附属（容器置顶 + RaiseTop 抢 z 序 +
/// 窗口守卫豁免），托管窗口与容器互搏 → 托管失效、托盘点击 / 右键无响应（真机 bug）。
/// 新模式不建容器、不置顶、不豁免守卫 —— 互搏的机制根本不存在。</para>
/// </summary>
public static class HostedAppPlanner
{
    /// <summary>
    /// 按<strong>应用</strong>（进程名列表）选窗：命中任一进程的可见、非最小化窗口全收
    /// （「应用打开之后默认显示在副屏」= 之后新开的窗口下一轮也会被收进来）。
    /// </summary>
    public static IReadOnlyList<HostedWindowCandidate> SelectWindows(
        IReadOnlyList<HostedWindowCandidate> candidates,
        IReadOnlyList<string> processNames)
    {
        if (candidates.Count == 0 || processNames is null || processNames.Count == 0)
        {
            return Array.Empty<HostedWindowCandidate>();
        }

        var wanted = processNames
            .Select(HostedAppSettings.NormalizeProcessName)
            .Where(n => n.Length > 0)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (wanted.Count == 0)
        {
            return Array.Empty<HostedWindowCandidate>();
        }

        return candidates
            .Where(c => c.IsVisible && !c.IsMinimized)
            .Where(c => wanted.Contains(HostedAppSettings.NormalizeProcessName(c.ProcessName)))
            .ToList();
    }

    /// <summary>
    /// 窗口从一块屏挪到另一块屏的目标矩形：<strong>保持大小</strong>，位置按
    /// 「窗口中心在原屏的相对比例」映射到目标屏（像 Windows 原生的「在另一块屏打开」），
    /// 最后夹到目标屏内完整可见（窗口比屏大时贴目标屏左上角）。
    /// </summary>
    public static ScreenRect ComputeTarget(ScreenRect window, ScreenRect fromScreen, ScreenRect toScreen)
    {
        var w = Math.Min(window.Width, toScreen.Width);
        var h = Math.Min(window.Height, toScreen.Height);

        double relX = 0.5;
        double relY = 0.5;
        if (fromScreen.Width > 0 && fromScreen.Height > 0)
        {
            var centerX = window.X + (window.Width / 2.0);
            var centerY = window.Y + (window.Height / 2.0);
            relX = (centerX - fromScreen.X) / fromScreen.Width;
            relY = (centerY - fromScreen.Y) / fromScreen.Height;
        }

        var x = toScreen.X + (relX * toScreen.Width) - (w / 2.0);
        var y = toScreen.Y + (relY * toScreen.Height) - (h / 2.0);

        // 夹到目标屏内完整可见。
        x = Math.Clamp(x, toScreen.X, toScreen.X + toScreen.Width - w);
        y = Math.Clamp(y, toScreen.Y, toScreen.Y + toScreen.Height - h);

        return new ScreenRect((int)Math.Round(x), (int)Math.Round(y), w, h);
    }

    /// <summary>
    /// 窗口是否已经「在目标屏上」：中心点落在屏矩形内即算。
    /// （托管的持续约束就是靠它判定要不要挪。）
    /// </summary>
    public static bool IsOnScreen(ScreenRect window, ScreenRect screen)
    {
        if (screen.Width <= 0 || screen.Height <= 0)
        {
            return false;
        }

        var centerX = window.X + (window.Width / 2.0);
        var centerY = window.Y + (window.Height / 2.0);
        return centerX >= screen.X && centerX < screen.X + screen.Width
            && centerY >= screen.Y && centerY < screen.Y + screen.Height;
    }

    /// <summary>
    /// 「选择要托管的应用」对话框的候选（纯逻辑，有单测）：按<strong>应用</strong>（进程名）分组，
    /// 每个应用取一个代表窗口标题 + 窗口数；可见、有标题、不是自己。
    /// </summary>
    /// <param name="candidates">枚举到的顶层窗口。</param>
    /// <param name="currentProcessName">自己（宿主）的进程名；不能把自己托管到副屏上。</param>
    /// <param name="hostedProcessNames">已在托管列表里的应用（界面用来标「已托管」）。</param>
    /// <returns>应用列表（按窗口数降序、再按名字）。</returns>
    public static IReadOnlyList<HostedAppCandidate> PickableApps(
        IReadOnlyList<HostedWindowCandidate> candidates,
        string? currentProcessName,
        IReadOnlyList<string>? hostedProcessNames = null)
    {
        var self = HostedAppSettings.NormalizeProcessName(currentProcessName);
        var hosted = (hostedProcessNames ?? Array.Empty<string>())
            .Select(HostedAppSettings.NormalizeProcessName)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        return candidates
            .Where(c => c.IsVisible && !c.IsMinimized)
            .Where(c => !string.IsNullOrWhiteSpace(c.Title))
            .Where(c => self.Length == 0
                || !string.Equals(HostedAppSettings.NormalizeProcessName(c.ProcessName), self, StringComparison.OrdinalIgnoreCase))
            .GroupBy(c => HostedAppSettings.NormalizeProcessName(c.ProcessName), StringComparer.OrdinalIgnoreCase)
            .Select(g => new HostedAppCandidate(
                g.Key,
                g.First().Title,
                g.Count(),
                hosted.Contains(g.Key)))
            .OrderByDescending(a => a.WindowCount)
            .ThenBy(a => a.ProcessName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }
}

/// <summary>一个可托管的应用（按进程名分组的窗口集合）。</summary>
/// <param name="ProcessName">进程名（不含 .exe）。</param>
/// <param name="SampleTitle">代表窗口标题（列表显示用）。</param>
/// <param name="WindowCount">该应用当前的窗口数。</param>
/// <param name="IsHosted">已在托管列表里。</param>
public sealed record HostedAppCandidate(
    string ProcessName,
    string SampleTitle,
    int WindowCount,
    bool IsHosted);
