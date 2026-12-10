using System.Windows;
using System.Windows.Controls;
using ScreenMate.App.Interop;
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

        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "自动（推荐）：按系统显示机制自动选策略", Tag = CursorBoundaryModes.Auto });
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "智能：副屏边缘无碎片，且能顶到屏幕最边缘", Tag = CursorBoundaryModes.Smart });
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "精确：光标能到屏幕最边缘（副屏边缘会有光标碎片）", Tag = CursorBoundaryModes.Exact });
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "保守：光标图像绝不越界（边缘差一点够不到）", Tag = CursorBoundaryModes.Conservative });
    }

    public string Title => "副屏";

    /// <inheritdoc />
    public string? Description => "接管哪块副屏、插拔时的行为、接缝处的光标策略，以及在副屏上托管应用窗口。";

    public void Load(AppSettings settings)
    {
        RefreshSecondaryScreens();
        RefreshHostedApp();
        RefreshCursorBoundary(settings);
        AutoTakeoverBox.IsChecked = settings.AutoTakeoverOnConnect;
        UpdateAutoTakeoverHint();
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
            ? item.Tag as string ?? CursorBoundaryModes.Conservative
            : CursorBoundaryModes.Conservative;


        settings.AutoTakeoverOnConnect = AutoTakeoverBox.IsChecked == true;
    }

    public void OnShown()
    {
        RefreshSecondaryScreens();
        UpdateSeamGapHint();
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

    private void OnAutoTakeoverChanged(object sender, RoutedEventArgs e) => UpdateAutoTakeoverHint();

    private void UpdateAutoTakeoverHint()
    {
        AutoTakeoverHint.Text = AutoTakeoverBox.IsChecked == true
            ? "已开启：只要插上副屏就自动接管（包括开机时已插着的副屏），不需要手动点托盘。"
            : "关闭时（默认）：插回副屏是否自动接管，取决于你上次是怎么离开接管模式的（被动拔屏会记住、手动退出会取消）。";
    }

    private void OnCursorBoundaryChanged(object sender, SelectionChangedEventArgs e) => UpdateCursorBoundaryHint();

    /// <summary>
    /// 「虚拟缝」提示：主屏与副屏在**桌面上**的缝隙。
    ///
    /// <para>缝不属于任何显示器 → 不会被任何屏幕渲染 → 光标越过接缝时多出来的那一截
    /// 落进缝里 → 看不见 → 内缩量可以缩到「墨迹 − 缝宽」→
    /// **死区与碎片同时消失**（这是不动系统的前提下唯一能两全的办法）。</para>
    /// </summary>
    private void UpdateSeamGapHint()
    {
        var primary = _context.PrimaryScreen();
        var gap = 0;
        foreach (var screen in _context.SecondaryScreens())
        {
            var (side, distance, overlap) = SeamGapPlanner.Classify(primary, screen.Rect);
            if (side == SeamSide.None || overlap <= 0)
            {
                continue;
            }

            gap = Math.Max(gap, distance);
        }

        SeamGapHint.Text = gap > 0
            ? $"当前虚拟缝：{gap} 物理像素（{gap / 2.0:F0} 逻辑像素 @200%）。"
              + "光标越过接缝时多出来的部分会落进缝里（缝不属于任何屏幕 → 不会被渲染）→ "
              + "接缝处既能贴到屏幕最边缘，另一块屏上也不会出现光标碎片。"
            : "当前没有虚拟缝（两块屏在桌面上紧贴）。"
              + "补充：若应用使用**自己的光标图案**接管鼠标（如部分游戏），我们无法裁剪它的位图"
              + "（只能改系统光标槽位），接缝处只能靠位置内缩挡住碎片 —— 代价是那条边差一点够得到"
              + "（实测约 24 逻辑像素）。系统光标不受影响（零溢出、零死区）。";
    }

    /// <summary>光标边界模式（精确 / 保守）。</summary>
    private void RefreshCursorBoundary(AppSettings settings)
    {
        var current = settings.CursorBoundaryMode;
        var match = CursorBoundaryBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, current, StringComparison.OrdinalIgnoreCase));
        CursorBoundaryBox.SelectedItem = match ?? CursorBoundaryBox.Items[0];

        UpdateCursorBoundaryHint();
        UpdateSeamGapHint();
    }

    private void UpdateCursorBoundaryHint()
    {
        var mode = CursorBoundaryBox.SelectedItem is ComboBoxItem item ? item.Tag as string : null;

        CursorBoundaryHint.Text = CursorBoundaryModes.IsConservative(mode)
            ? "保守（推荐）：裁剪矩形按光标墨迹范围内缩（约 24 物理像素 = 12 逻辑像素）——"
              + "光标图像绝不会画到副屏上。代价是主屏贴着副屏的那条边差 12 逻辑像素够不到。"
              + "硬件光标画在 GPU 独立平面上，应用层无法控制它的绘制范围——位置内缩是唯一 100% 可靠的物理解法。"
            : CursorBoundaryModes.IsSmart(mode)
                ? "智能（推荐）：把系统光标位图在接缝侧裁透明——副屏边缘无碎片，"
                  + "热点能到屏幕最边缘（贴边观感与单屏一致；没有相邻屏的角落段完全可达）。"
                  + "若位图替换在本机不生效，会自动退化为保守模式。"
                  + "例外：应用用自己的光标图案接管鼠标时（如部分游戏），系统光标槽位管不到它，"
                  + "那条边只能靠位置内缩挡住碎片（差约 24 逻辑像素）。"
                : CursorBoundaryModes.IsAuto(mode)
                    ? "自动：按系统状态选策略。MPO 关闭时用「精确」（完美）；MPO 开启时用「智能」（接缝裁剪位图）。"
                    : "精确：光标能到屏幕最边缘（和单屏一样）；"
                      + "代价是光标贴着边缘时，图像会有一小截画到副屏左缘（异缩放下是放大版的）。";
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
