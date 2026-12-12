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

        // 下拉只放短名字 —— 差别由下面那行说明和技术细节区讲清楚（docs/design/40 §七 文案规范）。
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "自动（推荐）", Tag = CursorBoundaryModes.Auto });
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "智能", Tag = CursorBoundaryModes.Smart });
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "精确", Tag = CursorBoundaryModes.Exact });
        CursorBoundaryBox.Items.Add(new ComboBoxItem { Content = "保守", Tag = CursorBoundaryModes.Conservative });
    }

    public string Title => "副屏";

    /// <inheritdoc />
    public string? Description => "接管哪块副屏，以及光标在接缝处的表现。";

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
        UpdateSeamGapDetail();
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
            ? "当前没有检测到副屏。"
            : $"检测到 {count} 块副屏，接管其中一块。";
    }

    private void OnRefreshDisplays(object sender, RoutedEventArgs e) => RefreshSecondaryScreens();

    private void OnAutoTakeoverChanged(object sender, RoutedEventArgs e) => UpdateAutoTakeoverHint();

    private void UpdateAutoTakeoverHint()
    {
        AutoTakeoverHint.Text = AutoTakeoverBox.IsChecked == true
            ? "已开启：插上副屏就接管。"
            : "关着时：上次是接管状态就接着接管，手动退过就不接管。";
    }

    private void OnCursorBoundaryChanged(object sender, SelectionChangedEventArgs e) => UpdateCursorBoundaryHint();

    /// <summary>
    /// 「虚拟缝」：主屏与副屏在**桌面上**的缝隙。
    ///
    /// <para>缝不属于任何显示器 → 不会被任何屏幕渲染 → 光标越过接缝时多出来的那一截
    /// 落进缝里 → 看不见 → 内缩量可以缩到「墨迹 − 缝宽」→
    /// **死区与碎片同时消失**（这是不动系统的前提下唯一能两全的办法）。</para>
    /// </summary>
    private void UpdateSeamGapDetail()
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

        SeamGapDetailsText.Text = gap > 0
            ? $"当前两块屏之间有 {gap} 物理像素的空隙（虚拟缝）：光标越过接缝时多出来的那一截会落进空隙里，"
              + "既不会在另一块屏上留下碎片，主屏的边缘也照样能贴到。"
            : "当前两块屏在桌面上紧贴，没有空隙：接缝处只能用「裁掉光标位图」或「位置内缩」的办法处理，"
              + "详见上面各模式的说明。";
    }

    /// <summary>光标边界模式（自动 / 智能 / 精确 / 保守）。</summary>
    private void RefreshCursorBoundary(AppSettings settings)
    {
        var current = settings.CursorBoundaryMode;
        var match = CursorBoundaryBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, current, StringComparison.OrdinalIgnoreCase));
        CursorBoundaryBox.SelectedItem = match ?? CursorBoundaryBox.Items[0];

        UpdateCursorBoundaryHint();
        UpdateSeamGapDetail();
    }

    /// <summary>
    /// 接缝策略的文案：一行摘要（页面主体）+ 详细说明（技术细节区）。
    ///
    /// <para>摘要只说「用户会看到什么」，细节才讲原理与例外（docs/design/40 §七 文案规范）。</para>
    /// </summary>
    private void UpdateCursorBoundaryHint()
    {
        var mode = CursorBoundaryBox.SelectedItem is ComboBoxItem item ? item.Tag as string : null;

        if (CursorBoundaryModes.IsAuto(mode))
        {
            CursorBoundaryHint.Text = "自动挑一个合适的策略，不用你操心。";
            CursorDetailsText.Text =
                "自动：按系统当前状态选 —— 系统没开多平面叠加（MPO）就用「精确」，开着就用「智能」。"
                + "\n\n智能：把系统光标的位图在接缝那一侧裁掉，副屏边缘就不会出现光标碎片，光标还能顶到屏幕最边缘。"
                + "个别机器上这个替换不生效，会自动退回「保守」。"
                + "\n\n精确：光标能贴到屏幕最边缘，和单屏一样；代价是贴着边缘时，光标会有一小截画到副屏那一侧"
                + "（两块屏缩放比例不同时更明显）。"
                + "\n\n保守：光标图像绝不会画到副屏上；代价是主屏贴着副屏的那条边差一点够不到（约 12 逻辑像素）。"
                + "硬件光标画在 GPU 的独立图层上，应用层控制不了它能画多大，只能靠位置内缩来挡。";
            return;
        }

        if (CursorBoundaryModes.IsSmart(mode))
        {
            CursorBoundaryHint.Text = "副屏边缘不会有碎片，光标也能顶到屏幕最边缘。";
            CursorDetailsText.Text =
                "智能：把系统光标的位图在接缝那一侧裁掉，副屏边缘就不会出现光标碎片，光标还能顶到屏幕最边缘。"
                + "个别机器上这个替换不生效，会自动退回「保守」。"
                + "\n\n如果应用用自己的光标图案接管鼠标（比如部分游戏），我们管不到它的位图，"
                + "那条边只能用「保守」的方式挡住碎片。";
            return;
        }

        if (string.Equals(mode, CursorBoundaryModes.Exact, StringComparison.OrdinalIgnoreCase))
        {
            CursorBoundaryHint.Text = "光标能顶到屏幕最边缘，副屏上可能出现一小截碎片。";
            CursorDetailsText.Text =
                "精确：光标能贴到屏幕最边缘，和单屏一样；代价是贴着边缘时，光标会有一小截画到副屏那一侧"
                + "（两块屏缩放比例不同时是放大版的，更明显）。"
                + "\n\n系统开着多平面叠加（MPO）时这个现象更常见 —— 硬件光标跨屏时不会被系统裁剪。";
            return;
        }

        CursorBoundaryHint.Text = "光标图像绝不越界，边缘差一点够不到。";
        CursorDetailsText.Text =
            "保守：光标图像绝不会画到副屏上；代价是主屏贴着副屏的那条边差一点够不到（约 12 逻辑像素）。"
            + "硬件光标画在 GPU 的独立图层上，应用层控制不了它能画多大 —— 位置内缩是唯一 100% 可靠的办法。";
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
            HostedHint.Text = "还没选目标应用：先切到那个窗口，再点「捕获当前窗口」。";
            return;
        }

        var name = hosted.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? hosted.ProcessName
            : hosted.ProcessName + ".exe";
        HostedHint.Text = $"接管时把 {name} 搬到副屏，退出接管后自动还原。"
            + "在副屏上操作它要按住过界手势键。";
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
