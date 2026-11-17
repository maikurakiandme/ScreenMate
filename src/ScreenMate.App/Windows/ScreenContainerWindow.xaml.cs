using System.Windows;
using System.Windows.Interop;
using ScreenMate.App.Hosting;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Windows;

/// <summary>
/// 副屏容器窗口：无边框、置顶、覆盖整块副屏，内嵌 WebView2 承载仪表盘。
/// 用 Win32 SetWindowPos 按物理像素定位，避开混合 DPI 下 WPF DIP 换算的坑。
/// </summary>
public partial class ScreenContainerWindow : Window
{
    private readonly DashboardHost _dashboard;
    private HwndSource? _source;

    public ScreenContainerWindow(DashboardHost dashboard)
    {
        InitializeComponent();
        _dashboard = dashboard;
        SourceInitialized += OnSourceInitialized;
    }

    /// <summary>显示器拓扑变化（热插拔）。</summary>
    public event EventHandler? DisplayConfigurationChanged;

    /// <summary>系统从睡眠/息屏恢复（需要重新定位容器、重申裁剪）。</summary>
    public event EventHandler? PowerResumed;

    private ScreenRect _lastTarget;

    public async Task ShowOnScreenAsync(ScreenRect target, int columns = 4, string? wallpaperFolder = null)
    {
        _lastTarget = target;
        if (!IsVisible)
        {
            Show();
        }

        PlaceOnScreen(target);
        await _dashboard.EnsureReadyAsync(Browser, columns, wallpaperFolder);
    }

    /// <summary>重新按目标区域定位（息屏恢复 / 拓扑变化后）。</summary>
    public void ReapplyPlacement()
    {
        if (IsVisible && !_lastTarget.IsEmpty)
        {
            PlaceOnScreen(_lastTarget);
        }
    }

    public void HideSurface() => Hide();

    public void ReloadDashboard() => _dashboard.Reload();

    private void PlaceOnScreen(ScreenRect target)
    {
        var handle = new WindowInteropHelper(this).Handle;
        NativeMethods.SetWindowPos(
            handle,
            NativeMethods.HWND_TOPMOST,
            target.X,
            target.Y,
            target.Width,
            target.Height,
            NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var helper = new WindowInteropHelper(this);
        _source = HwndSource.FromHwnd(helper.Handle);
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
