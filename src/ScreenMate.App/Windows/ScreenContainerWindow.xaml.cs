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

    public async Task ShowOnScreenAsync(ScreenRect target, int columns = 4)
    {
        if (!IsVisible)
        {
            Show();
        }

        PlaceOnScreen(target);
        await _dashboard.EnsureReadyAsync(Browser, columns);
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
        if (msg == WM_DISPLAYCHANGE)
        {
            DisplayConfigurationChanged?.Invoke(this, EventArgs.Empty);
        }

        return IntPtr.Zero;
    }
}
