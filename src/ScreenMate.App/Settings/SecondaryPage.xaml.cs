using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>副屏设置：接管哪块副屏 + 在副屏上托管一个应用窗口。</summary>
public partial class SecondaryPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;

    public SecondaryPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        HostedPlacementBox.Items.Add("铺满副屏");
        HostedPlacementBox.Items.Add("左半屏");
        HostedPlacementBox.Items.Add("右半屏");
        HostedPlacementBox.Items.Add("上半屏");
        HostedPlacementBox.Items.Add("下半屏");

        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "精确：光标能到屏幕最边缘", Tag = CursorBoundaryModes.Exact });
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "保守：光标图像绝不越界", Tag = CursorBoundaryModes.Conservative });
    }

    public string Title => "副屏";

    public void Load(AppSettings settings)
    {
        RefreshSecondaryScreens();
        RefreshHostedApp();
        RefreshCursorBoundary(settings);
    }

    public void Capture(AppSettings settings)
    {
        settings.SecondaryScreenId = SecondaryScreenBox.SelectedItem is ComboBoxItem screen
            ? screen.Tag as string ?? string.Empty
            : string.Empty;

        settings.HostedApp = new HostedAppSettings
        {
            Enabled = HostedEnabledBox.IsChecked == true,
            ProcessName = HostedProcessBox.Text.Trim(),
            Title = HostedTitleBox.Text.Trim(),
            Placement = (HostedAppPlacement)Math.Max(0, HostedPlacementBox.SelectedIndex),
        };

        settings.CursorBoundaryMode = CursorBoundaryBox.SelectedItem is ComboBoxItem item
            ? item.Tag as string ?? CursorBoundaryModes.Exact
            : CursorBoundaryModes.Exact;
    }

    public void OnShown()
    {
        RefreshSecondaryScreens();
    }

    /// <summary>刷新副屏列表（设置窗口可能被反复打开，显示器拓扑会变）。</summary>
    private void RefreshSecondaryScreens()
    {
        var current = _context.Settings.SecondaryScreenId;
        SecondaryScreenBox.Items.Clear();
        SecondaryScreenBox.Items.Add(new ComboBoxItem { Content = "自动（第一块副屏）", Tag = string.Empty });

        foreach (var screen in _context.SecondaryScreens())
        {
            SecondaryScreenBox.Items.Add(new ComboBoxItem
            {
                Content = screen.Label,
                Tag = screen.Id,
            });
        }

        var match = SecondaryScreenBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, current, StringComparison.OrdinalIgnoreCase));
        SecondaryScreenBox.SelectedItem = match ?? SecondaryScreenBox.Items[0];

        var count = _context.SecondaryScreens().Count;
        SecondaryScreenHint.Text = count == 0
            ? "当前没有检测到副屏（开发模式下可用托盘「开发：模拟副屏」）。"
            : $"检测到 {count} 块副屏。接管模式只接管选中的这一块，其余副屏保持正常桌面。";
    }

    private void OnRefreshDisplays(object sender, RoutedEventArgs e) => RefreshSecondaryScreens();

    private void OnCursorBoundaryChanged(object sender, SelectionChangedEventArgs e) => UpdateCursorBoundaryHint();

    /// <summary>光标边界模式（精确 / 保守）。</summary>
    private void RefreshCursorBoundary(AppSettings settings)
    {
        var current = settings.CursorBoundaryMode;
        var match = CursorBoundaryBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, current, StringComparison.OrdinalIgnoreCase));
        CursorBoundaryBox.SelectedItem = match ?? CursorBoundaryBox.Items[0];

        UpdateCursorBoundaryHint();
    }

    private void UpdateCursorBoundaryHint()
    {        var conservative = CursorBoundaryBox.SelectedItem is ComboBoxItem item
            && string.Equals(item.Tag as string, CursorBoundaryModes.Conservative, StringComparison.OrdinalIgnoreCase);

        CursorBoundaryHint.Text = conservative
            ? "保守：裁剪矩形在相邻边按光标墨迹范围（200% 缩放下 24 像素左右）内缩，"
              + "所以光标图像绝不会画到副屏上；代价是主屏贴着副屏的那条边差一个光标宽度够不到。"
            : "精确：裁剪矩形就是主屏完整矩形，光标能到屏幕最边缘（和单屏一样）；"
              + "代价是光标贴着边缘时，图像可能有一小截画到副屏左缘（一个箭头尖大小的碎片）。";
    }

    private void RefreshHostedApp()
    {
        var hosted = _context.Settings.HostedApp;
        HostedEnabledBox.IsChecked = hosted.Enabled;
        HostedProcessBox.Text = hosted.ProcessName;
        HostedTitleBox.Text = hosted.Title;
        HostedPlacementBox.SelectedIndex = (int)hosted.Placement;

        UpdateHostedHint();
    }

    private void UpdateHostedHint()
    {
        var hosted = _context.Settings.HostedApp;
        if (string.IsNullOrWhiteSpace(hosted.ProcessName))
        {
            HostedHint.Text = "还没选目标应用：先切到那个应用的窗口，再点「捕获当前窗口」。";
            return;
        }

        var name = hosted.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? hosted.ProcessName
            : hosted.ProcessName + ".exe";
        HostedHint.Text = $"接管模式启用时，把 {name}"
            + (string.IsNullOrWhiteSpace(hosted.Title) ? string.Empty : $"（标题包含「{hosted.Title}」）")
            + " 的窗口搬到副屏；退出接管后自动还原。副屏上的应用需要长按过界手势键才能点击。";
    }

    private void OnCaptureHostedWindow(object sender, RoutedEventArgs e)
    {
        var captured = _context.CaptureForegroundWindow();
        if (captured is null)
        {
            Dialogs.Info(this, "没抓到前台窗口。请先切到目标应用的窗口（不要停在设置窗口上），再点一次「捕获当前窗口」。", "捕获窗口");
            return;
        }

        HostedEnabledBox.IsChecked = true;
        HostedProcessBox.Text = captured.Value.ProcessName;
        HostedTitleBox.Text = captured.Value.Title;
        UpdateHostedHint();
    }
}
