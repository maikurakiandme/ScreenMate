using System.IO;
using System.Windows;
using System.Windows.Controls;
using ScreenMate.App.Interop;
using ScreenMate.Content.Hosting;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>副屏设置：接管哪块副屏 + 托管应用（2026-12-12 重做为应用列表）。</summary>
public partial class SecondaryPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;

    /// <summary>待保存的托管应用列表（点「保存」才写回设置）。</summary>
    private List<string> _pendingHostedApps = new();

    public SecondaryPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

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
            ProcessNames = _pendingHostedApps.ToList(),
        };

        settings.CursorBoundaryMode = CursorBoundaryBox.SelectedItem is ComboBoxItem item
            ? item.Tag as string ?? CursorBoundaryModes.Auto
            : CursorBoundaryModes.Auto;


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
    /// <para>摘要只说「用户会看到什么」，细节才讲原理与例外（docs/design/40 §七 文案规范）。
    /// 「自动」的摘要里直接写<b>当前会用哪个</b> —— 用户最困惑的就是「自动和智能有什么区别」
    /// （2026-12-12）。</para>
    /// </summary>
    private void UpdateCursorBoundaryHint()
    {
        var mode = CursorBoundaryBox.SelectedItem is ComboBoxItem item ? item.Tag as string : null;

        if (CursorBoundaryModes.IsAuto(mode))
        {
            var mpoDisabled = MultiPlaneOverlayProbe.IsDisabled();
            var resolved = CursorBoundaryModes.ResolveEffective(CursorBoundaryModes.Auto, mpoDisabled);
            var resolvedName = resolved == CursorBoundaryModes.Exact ? "精确" : "智能";

            CursorBoundaryHint.Text = $"推荐。现在会用「{resolvedName}」，系统状态变了会自己换。";
            CursorDetailsText.Text =
                "自动（推荐，第一次安装选它就行）：不是第四种策略，而是按系统状态帮你挑 —— "
                + "系统没开多平面叠加（MPO，硬件光标图层）就用「精确」，开着就用「智能」。"
                + $"当前系统：{(mpoDisabled ? "没开多平面叠加" : "开着多平面叠加")} → 用「{resolvedName}」。"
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
                + "\n\n这是「自动」在系统开着多平面叠加时会选的策略；直接选它 = 锁定不换。"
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
        _pendingHostedApps = hosted.ProcessNames.ToList();

        RefreshHostedAppsPanel();
    }

    /// <summary>托管应用列表（每行：应用名 + 移除按钮）。</summary>
    private void RefreshHostedAppsPanel()
    {
        HostedAppsPanel.Children.Clear();
        foreach (var name in _pendingHostedApps)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
            row.Children.Add(new TextBlock
            {
                Text = name,
                VerticalAlignment = VerticalAlignment.Center,
            });

            var remove = new Button
            {
                Content = "移除",
                Margin = new Thickness(8, 0, 0, 0),
                Tag = name,
            };
            remove.Click += OnRemoveHostedApp;
            row.Children.Add(remove);
            HostedAppsPanel.Children.Add(row);
        }

        UpdateHostedHint();
    }

    private void UpdateHostedHint()
    {
        HostedHint.Text = _pendingHostedApps.Count == 0
            ? "还没选托管应用：点「添加应用…」从打开的应用里挑。"
            : $"共 {_pendingHostedApps.Count} 个应用：开着托管模式就一直在副屏，关了就回主屏。";
    }

    private void OnPickHostedApps(object sender, RoutedEventArgs e)
    {
        // 候选 = 当前打开的应用（按进程分组）；已入列的标「已托管」。
        var candidates = _context.ListHostedApps()
            .Select(a => a with { IsHosted = _pendingHostedApps.Contains(a.ProcessName, StringComparer.OrdinalIgnoreCase) })
            .ToList();
        var picker = new HostedAppPickerWindow(candidates)
        {
            Owner = Window.GetWindow(this),
        };

        if (picker.ShowDialog() != true || picker.SelectedProcessNames.Count == 0)
        {
            return;
        }

        foreach (var name in picker.SelectedProcessNames)
        {
            var normalized = HostedAppSettings.NormalizeProcessName(name);
            if (normalized.Length > 0 && !_pendingHostedApps.Contains(normalized, StringComparer.OrdinalIgnoreCase))
            {
                _pendingHostedApps.Add(normalized);
            }
        }

        RefreshHostedAppsPanel();
    }

    private void OnRemoveHostedApp(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string name })
        {
            return;
        }

        _pendingHostedApps.RemoveAll(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase));
        RefreshHostedAppsPanel();
    }
}
