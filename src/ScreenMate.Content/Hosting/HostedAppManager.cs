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
    /// <summary>枚举所有顶层窗口（含标题与进程名）。</summary>
    IReadOnlyList<HostedWindowCandidate> Enumerate();

    /// <summary>当前前台窗口（用于「捕获当前窗口」）。</summary>
    HostedWindowCandidate? GetForeground();

    /// <summary>把窗口移动到目标矩形（保持当前 z 序不变）。</summary>
    void Move(nint handle, ScreenRect target);

    /// <summary>把窗口提到最前（topmost 之上层）。</summary>
    void BringToTop(nint handle);

    /// <summary>记录窗口当前的放置信息（位置 + 显示状态 + z 序层），用于之后还原。</summary>
    void RememberPlacement(nint handle);

    /// <summary>还原之前记录的放置信息。</summary>
    void RestorePlacement(nint handle);
}

/// <summary>
/// 宿主应用管理器：把一个第三方应用窗口托管到副屏上显示。
/// 纯逻辑部分（选窗、目标矩形计算）在这里，Win32 细节在 App/Interop。
/// 语义见 docs/design/09-multi-display-and-hosted-app.md。
/// </summary>
public sealed class HostedAppManager
{
    private readonly IHostedWindowService _windows;
    private nint _hostedHandle;
    private bool _remembered;

    public HostedAppManager(IHostedWindowService windows)
    {
        _windows = windows ?? throw new ArgumentNullException(nameof(windows));
    }

    /// <summary>当前是否托管着一个窗口。</summary>
    public bool IsAttached => _hostedHandle != 0;

    /// <summary>当前托管的窗口句柄（未托管 = 0）。</summary>
    public nint HostedHandle => _hostedHandle;

    /// <summary>
    /// 窗口守卫豁免判定：托管中的窗口不能被搬回主屏。
    /// </summary>
    public bool IsExempt(nint handle) => handle != 0 && handle == _hostedHandle;

    /// <summary>
    /// 把匹配到的窗口托管到副屏。返回被托管的窗口（没匹配到返回 null）。
    /// </summary>
    public HostedWindowCandidate? Attach(HostedAppSettings settings, ScreenRect screen)
    {
        if (settings is null || !settings.Enabled || string.IsNullOrWhiteSpace(settings.ProcessName))
        {
            Detach();
            return null;
        }

        var candidates = _windows.Enumerate();
        var match = SelectWindow(candidates, settings);
        if (match is null)
        {
            Detach();
            return null;
        }

        // 已经在托管同一个窗口 → 只更新位置。
        if (_hostedHandle != match.Value.Handle)
        {
            Detach();
            _windows.RememberPlacement(match.Value.Handle);
            _remembered = true;
            _hostedHandle = match.Value.Handle;
        }

        _windows.Move(_hostedHandle, ComputeTarget(screen, settings.Placement));
        _windows.BringToTop(_hostedHandle);
        return match;
    }

    /// <summary>还原托管窗口到原位置（退出接管时调用）。</summary>
    public void Detach()
    {
        if (_hostedHandle == 0)
        {
            return;
        }

        if (_remembered)
        {
            try
            {
                _windows.RestorePlacement(_hostedHandle);
            }
            catch (Exception)
            {
                // 窗口可能已被关闭；还原失败不影响其他清理。
            }
        }

        _remembered = false;
        _hostedHandle = 0;
    }

    /// <summary>把托管窗口重新提到最前（容器重新置顶后调用，否则会被盖住）。</summary>
    public void RaiseTop()
    {
        if (_hostedHandle == 0)
        {
            return;
        }

        _windows.BringToTop(_hostedHandle);
    }

    /// <summary>
    /// 选窗：进程名匹配 → 标题匹配（若配置了）→ 可见且未最小化 → 面积最大者胜出。
    /// </summary>
    public static HostedWindowCandidate? SelectWindow(
        IReadOnlyList<HostedWindowCandidate> candidates,
        HostedAppSettings settings)
    {
        if (candidates.Count == 0 || settings is null)
        {
            return null;
        }

        var wanted = Normalize(settings.ProcessName);
        if (wanted.Length == 0)
        {
            return null;
        }

        var title = settings.Title?.Trim() ?? string.Empty;

        HostedWindowCandidate? best = null;
        foreach (var candidate in candidates)
        {
            if (!candidate.IsVisible || candidate.IsMinimized)
            {
                continue;
            }

            if (!string.Equals(Normalize(candidate.ProcessName), wanted, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (title.Length > 0
                && !candidate.Title.Contains(title, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if (best is null || candidate.Rect.Width * candidate.Rect.Height > best.Value.Rect.Width * best.Value.Rect.Height)
            {
                best = candidate;
            }
        }

        return best;
    }

    /// <summary>进程名归一化：去掉 .exe 后缀与空白。</summary>
    public static string Normalize(string? processName)
    {
        var name = (processName ?? string.Empty).Trim();
        if (name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return name;
    }

    /// <summary>
    /// 「选择窗口」对话框的候选（纯逻辑，有单测）：可见、有标题、未最小化、不是自己。
    ///
    /// <para><b>为什么不能用「捕获当前窗口」</b>（2026-12-12 用户实测指出）：
    /// 点按钮那一刻前台窗口永远是设置窗口自己 —— 捕获永远抓不到别的应用。
    /// 改成「列出来让用户挑」才成立。</para>
    /// </summary>
    /// <param name="candidates">枚举到的顶层窗口。</param>
    /// <param name="currentProcessName">自己（宿主）的进程名；不能把设置窗托管到副屏上。</param>
    /// <returns>可选窗口（保持枚举顺序 = z 序）。</returns>
    public static IReadOnlyList<HostedWindowCandidate> PickableWindows(
        IReadOnlyList<HostedWindowCandidate> candidates,
        string? currentProcessName)
    {
        var self = Normalize(currentProcessName);
        var result = new List<HostedWindowCandidate>();

        foreach (var candidate in candidates)
        {
            // 最小化的窗口托管过去也看不见（搬运不改显示状态）→ 不列；先恢复再选。
            if (!candidate.IsVisible || candidate.IsMinimized)
            {
                continue;
            }

            if (string.IsNullOrWhiteSpace(candidate.Title))
            {
                continue;
            }

            if (self.Length > 0 && string.Equals(Normalize(candidate.ProcessName), self, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            result.Add(candidate);
        }

        return result;
    }

    /// <summary>按摆放方式算出托管窗口在副屏上的目标矩形。</summary>
    public static ScreenRect ComputeTarget(ScreenRect screen, HostedAppPlacement placement)
    {
        switch (placement)
        {
            case HostedAppPlacement.LeftHalf:
                return new ScreenRect(screen.X, screen.Y, screen.Width / 2, screen.Height);
            case HostedAppPlacement.RightHalf:
                return new ScreenRect(
                    screen.X + (screen.Width / 2),
                    screen.Y,
                    screen.Width - (screen.Width / 2),
                    screen.Height);
            case HostedAppPlacement.TopHalf:
                return new ScreenRect(screen.X, screen.Y, screen.Width, screen.Height / 2);
            case HostedAppPlacement.BottomHalf:
                return new ScreenRect(
                    screen.X,
                    screen.Y + (screen.Height / 2),
                    screen.Width,
                    screen.Height - (screen.Height / 2));
            case HostedAppPlacement.Full:
            default:
                return screen;
        }
    }
}
