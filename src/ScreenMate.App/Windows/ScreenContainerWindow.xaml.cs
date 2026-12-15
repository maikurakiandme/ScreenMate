using System.Windows;
using System.Windows.Interop;
using ScreenMate.App.Hosting;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Windows;

/// <summary>
/// 副屏容器窗口：无边框、置顶、覆盖整块副屏，内嵌 WebView2 承载仪表盘。
/// 用 Win32 SetWindowPos 按物理像素定位，避开混合 DPI 下 WPF DIP 换算的坑。
///
/// 开发预览模式：模拟副屏在物理上不存在，容器改以普通窗口形态摆在主屏上，
/// 让仪表盘/插件在无外接屏时也能看见、能点。
/// </summary>
public partial class ScreenContainerWindow : Window
{
    private readonly DashboardHost _dashboard;
    private readonly Func<ScreenRect> _primaryProvider;
    private HwndSource? _source;
    private bool _previewMode;
    private ScreenRect _previewTarget;

    /// <summary>窗口句柄（缓存下来，供非 UI 线程的 z 序守护使用）。</summary>
    private nint _handle;

    /// <summary>容器当前占据的屏幕矩形（缓存下来，避免跨线程读 WPF 状态）。</summary>
    private ScreenRect _surfaceRect;

    public ScreenContainerWindow(DashboardHost dashboard, Func<ScreenRect>? primaryProvider = null)
    {
        InitializeComponent();
        _dashboard = dashboard;
        _primaryProvider = primaryProvider ?? (() => default);
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>显示器拓扑变化（热插拔）。</summary>
    public event EventHandler? DisplayConfigurationChanged;

    /// <summary>系统从睡眠/息屏恢复（需要重新定位容器、重申裁剪）。</summary>
    public event EventHandler? PowerResumed;

    /// <summary>容器表面显隐变化（true = 已显示）。运行时状态协调器据此暂停/恢复页面（docs/research/10）。</summary>
    public event EventHandler<bool>? SurfaceVisibilityChanged;

    private ScreenRect _lastTarget;
    private bool _surfaceVisible;

    public async Task ShowOnScreenAsync(ScreenRect target, int columns = 4, string? wallpaperFolder = null)
    {
        _lastTarget = target;
        if (!IsVisible)
        {
            Show();
        }

        SetSurfaceVisible(IsVisible);

        if (_previewMode)
        {
            _previewTarget = target;
            PlacePreview(target);
        }
        else
        {
            PlaceOnScreen(target);
        }

        await _dashboard.EnsureReadyAsync(Browser, columns, wallpaperFolder);
    }

    /// <summary>切换开发预览模式：容器以普通窗口形态摆在主屏上，而不是全屏盖副屏。</summary>
    public void SetPreviewMode(bool enabled, ScreenRect simulatedTarget)
    {
        _previewMode = enabled;
        _previewTarget = simulatedTarget;

        if (enabled)
        {
            Title = $"ScreenMate（开发预览：模拟副屏 {simulatedTarget.Width}x{simulatedTarget.Height} @ {simulatedTarget.X},{simulatedTarget.Y}）";
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanResize;
            Topmost = false;
            ShowInTaskbar = true;
            ShowActivated = true;
        }
        else
        {
            Title = "ScreenMate";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = false;
        }

        if (IsVisible)
        {
            if (_previewMode)
            {
                PlacePreview(_previewTarget);
            }
            else if (!_lastTarget.IsEmpty)
            {
                PlaceOnScreen(_lastTarget);
            }
        }
    }

    /// <summary>重新按目标区域定位（息屏恢复 / 拓扑变化后）。</summary>
    public void ReapplyPlacement()
    {
        if (!IsVisible)
        {
            return;
        }

        if (_previewMode)
        {
            PlacePreview(_previewTarget);
        }
        else if (!_lastTarget.IsEmpty)
        {
            PlaceOnScreen(_lastTarget);
        }
    }

    public void HideSurface()
    {
        Hide();
        SetSurfaceVisible(false);
    }

    /// <summary>只给「真正从显示变隐藏 / 从隐藏变显示」时发事件（避免重入重复发）。</summary>
    private void SetSurfaceVisible(bool visible)
    {
        if (_surfaceVisible == visible)
        {
            return;
        }

        _surfaceVisible = visible;
        SurfaceVisibilityChanged?.Invoke(this, visible);
    }

    /// <summary>当前摆位快照（重建窗口时迁移用，见 docs/design/26）。</summary>
    public ContainerPlacement CapturePlacement() => new(
        _previewMode,
        _previewTarget,
        _lastTarget);

    /// <summary>
    /// 撤下并释放窗口（含 WebView2）。
    /// 渲染目标死掉后恢复用：旧窗口整个丢弃，新窗口重新建（新的 HwndTarget = 新渲染目标）。
    /// </summary>
    public void DisposeSurface()
    {
        try
        {
            if (IsVisible)
            {
                Hide();
            }

            SetSurfaceVisible(false);

            // WebView2 要显式释放，否则浏览器进程会赖着不走（换窗口 = 换渲染目标，也换浏览器实例）。
            Browser.Dispose();
            Close();
        }
        catch (Exception)
        {
            // 关旧窗口失败不能影响新窗口；调用方已换绑到新窗口。
        }
    }

    /// <summary>摆位快照（预览态 / 预览目标 / 上屏目标）。</summary>
    public readonly record struct ContainerPlacement(bool PreviewMode, ScreenRect PreviewTarget, ScreenRect LastTarget)
    {
        /// <summary>恢复到新窗口。</summary>
        public void RestoreTo(ScreenContainerWindow window)
        {
            if (PreviewMode)
            {
                window.SetPreviewMode(true, PreviewTarget);
            }
            else
            {
                window.SetPreviewMode(false, PreviewTarget);
            }
        }
    }

    /// <summary>
    /// z 序守护：容器被别的窗口盖住时重新置顶。
    ///
    /// 判定方式：EnumWindows 自上而下枚举 z 序，找容器之上的可见窗口；
    /// 只要有一个与容器区域相交、且不属于本进程（也不在豁免名单里），就认为容器被盖住了。
    /// 只在真被盖住时才动作，避免无谓地抢 z 序（实现见 docs/design/10-takeover-robustness.md）。
    ///
    /// 本方法会在定时器线程上调用，因此只用缓存的句柄与矩形，不碰 WPF 对象。
    /// </summary>
    /// <param name="exempt">豁免窗口判定（例：被托管的宿主应用窗口本来就该压在容器上面）。</param>
    /// <returns>true = 本次重新置顶了。</returns>
    public bool EnsureTopmost(Func<nint, bool>? exempt = null)
    {
        var handle = _handle;
        if (handle == IntPtr.Zero || !NativeMethods.IsWindowVisible(handle))
        {
            return false;
        }

        var target = _surfaceRect;
        if (target.IsEmpty)
        {
            return false;
        }

        var covered = false;
        NativeMethods.EnumWindows((h, _) =>
        {
            if (h == handle)
            {
                // 找到容器了，它上面的窗口都已经检查过。
                return false;
            }

            if (!NativeMethods.IsWindowVisible(h) || NativeMethods.IsIconic(h))
            {
                return true;
            }

            if (exempt?.Invoke(h) == true)
            {
                return true;
            }

            NativeMethods.GetWindowThreadProcessId(h, out var pid);
            if (pid == (uint)Environment.ProcessId)
            {
                return true;
            }

            if (!NativeMethods.GetWindowRect(h, out var rect))
            {
                return true;
            }

            var window = new ScreenRect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top);
            if (!window.IntersectsWith(target))
            {
                return true;
            }

            covered = true;
            return false;
        }, IntPtr.Zero);

        if (!covered)
        {
            return false;
        }

        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HWND_TOPMOST,
            0,
            0,
            0,
            0,
            NativeMethods.SWP_NOMOVE | NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE);
        return true;
    }

    private void PlaceOnScreen(ScreenRect target)
    {
        var handle = new WindowInteropHelper(this).Handle;
        _surfaceRect = target;
        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HWND_TOPMOST,
            target.X,
            target.Y,
            target.Width,
            target.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    /// <summary>
    /// 预览摆位：把「模拟副屏」按 1:1（放得下时）摆在主屏中央。
    /// 1:1 保证仪表盘布局与真实副屏一致；放不下才等比缩小。
    /// </summary>
    private void PlacePreview(ScreenRect target)
    {
        var preview = ComputePreviewRect(target);
        if (preview.IsEmpty)
        {
            PlaceOnScreen(target);
            return;
        }

        var handle = new WindowInteropHelper(this).Handle;
        _surfaceRect = preview;
        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HWND_TOP,
            preview.X,
            preview.Y,
            preview.Width,
            preview.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    /// <summary>
    /// 预览摆位计算：把「模拟副屏」按 1:1（放得下时）摆在主屏中央；放不下才等比缩小。
    /// 抽成纯函数，宿主应用在开发模式下要跟着这个矩形走（这样才能看见）。
    /// </summary>
    public ScreenRect ComputePreviewRect(ScreenRect target)
    {
        var primary = _primaryProvider();
        if (primary.IsEmpty)
        {
            return default;
        }

        var factor = Math.Min(
            1.0,
            Math.Min((primary.Width - 80) / (double)target.Width, (primary.Height - 80) / (double)target.Height));
        factor = Math.Max(factor, 0.2);

        var width = (int)Math.Round(target.Width * factor);
        var height = (int)Math.Round(target.Height * factor);
        var x = primary.X + ((primary.Width - width) / 2);
        var y = primary.Y + ((primary.Height - height) / 2);

        return new ScreenRect(x, y, width, height);
    }

    /// <summary>
    /// 容器当前实际占据的屏幕矩形（预览模式 = 预览窗位置；正常模式 = 整块副屏）。
    /// 宿主应用窗口要贴在容器之上，所以它得知道这块矩形。
    /// </summary>
    public ScreenRect SurfaceRect => _previewMode
        ? ComputePreviewRect(_previewTarget)
        : _lastTarget;

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        _source = HwndSource.FromHwnd(helper.Handle);
        _handle = helper.Handle;
        _source?.AddHook(WindowProc);
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_DISPLAYCHANGE = 0x007E;
        const int WM_POWERBROADCAST = 0x0218;
        const int PBT_APMRESUMEAUTOMATIC = 0x0012;

        if (msg == WM_DISPLAYCHANGE)
        {
            DisplayConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }
        else if (msg == WM_POWERBROADCAST && wParam.ToInt32() == PBT_APMRESUMEAUTOMATIC)
        {
            PowerResumed?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }
}
