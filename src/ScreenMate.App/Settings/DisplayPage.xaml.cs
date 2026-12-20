using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>显示：副屏上显示什么 —— 网格列数、自由布局、各卡片位置与内容预设。</summary>
public partial class DisplayPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;

    /// <summary>待保存的布局（先存在页面里，点「保存」才写回设置；取消则丢弃）。</summary>
    private string _pendingMode = LayoutModes.Grid;

    private List<LayoutItem> _pendingLayout = new();

    public DisplayPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        // 内容预设（场景）：控件要 SettingsContext，只能代码里构造（XAML 里的控件没有无参构造）。
        ScenesHost.Content = new SceneSection(context);

        ColumnsBox.Items.Add(new ColumnsChoice("自动（推荐）", 0));
        ColumnsBox.Items.Add(new ColumnsChoice("2 列", 2));
        ColumnsBox.Items.Add(new ColumnsChoice("3 列", 3));
        ColumnsBox.Items.Add(new ColumnsChoice("4 列", 4));
    }

    public string Title => "显示";

    /// <inheritdoc />
    public string? Description => "副屏上显示什么：卡片怎么排，以及一组内容预设。";

    public void Load(AppSettings settings)
    {
        _pendingMode = string.IsNullOrWhiteSpace(settings.LayoutMode) ? LayoutModes.Grid : settings.LayoutMode;
        _pendingLayout = settings.Layout.ToList();
        SelectColumns(settings.DashboardColumns);
        RefreshLayoutSummary();
    }

    public void Capture(AppSettings settings)
    {
        settings.DashboardColumns = ColumnsBox.SelectedItem is ColumnsChoice choice ? choice.Value : 0;
        settings.LayoutMode = _pendingMode;
        settings.Layout = _pendingLayout.ToList();
    }

    public void OnShown()
    {
        RefreshLayoutSummary();
        (ScenesHost.Content as SceneSection)?.Refresh();
    }

    private void RefreshLayoutSummary()
    {
        var free = string.Equals(_pendingMode, LayoutModes.Free, StringComparison.OrdinalIgnoreCase);

        LayoutModeText.Text = free
            ? $"当前是自由布局（{_pendingLayout.Count} 张卡片自定义了位置）。"
            : "当前是固定网格布局。";

        // 一行 = 缩略图 + 名字；精确的上下左右数据收进「位置数据」折叠区（2026-12-12）。
        // 网格格子（缩略图在上、名字在下）：充分利用横向空间，插件多了不用翻长列表。
        LayoutRowsPanel.Children.Clear();
        var details = new List<string>();

        var wallpaperItem = _pendingLayout.FirstOrDefault(l =>
            string.Equals(l.PluginId, "wallpaper", StringComparison.OrdinalIgnoreCase));
        AddLayoutRow("壁纸", wallpaperItem, "（铺满副屏）", details);

        foreach (var plugin in _context.PluginService.ListAll())
        {
            var item = _pendingLayout.FirstOrDefault(l => string.Equals(l.PluginId, plugin.Id, StringComparison.OrdinalIgnoreCase));
            AddLayoutRow(plugin.HasGlyph ? plugin.Name : $"{plugin.Badge}  {plugin.Name}", item, "（网格默认位置）", details);
        }

        LayoutDetailsText.Text = string.Join("\n", details);
    }

    /// <summary>一个网格格子 = 缩略图 + 名字（精确数据进折叠区）。
    /// 格子宽复用「短输入宽度」token（160）：不是新尺寸，内容列 1000 宽下一行 5~6 个。</summary>
    private void AddLayoutRow(string name, LayoutItem? item, string emptyText, List<string> details)
    {
        var cell = new Grid { Margin = new Thickness(0, 4, 8, 4) };
        cell.SetResourceReference(FrameworkElement.WidthProperty, "InputWidthNarrowValue");
        cell.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        cell.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var thumb = MakeThumbnail(item);
        Grid.SetColumn(thumb, 0);
        cell.Children.Add(thumb);

        var label = new TextBlock
        {
            Text = name,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        Grid.SetColumn(label, 1);
        cell.Children.Add(label);
        LayoutRowsPanel.Children.Add(cell);

        details.Add(item is null
            ? $"{name}：{emptyText}"
            : $"{name}：左 {item.X:P0} · 上 {item.Y:P0} · 宽 {item.W:P0} · 高 {item.H:P0}");
    }

    /// <summary>
    /// 卡片缩略图：小「屏幕」里按比例画出卡片矩形。布局存的是比例（0..1），缩略图天然适配。
    /// 纯展示，不参与保存。
    /// </summary>
    private static FrameworkElement MakeThumbnail(LayoutItem? item)
    {
        // 56×32（官方间距 ramp 上的值），比例接近 16:9。
        const double thumbWidth = 56;
        const double thumbHeight = 32;

        var screen = new Border
        {
            Width = thumbWidth,
            Height = thumbHeight,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        screen.SetResourceReference(Border.BackgroundProperty, "SurfaceSecondaryBrush");
        screen.SetResourceReference(Border.BorderBrushProperty, "StrokeDefaultBrush");
        screen.SetResourceReference(Border.CornerRadiusProperty, "RadiusSmallCorner");

        var x = item is null ? 0 : Math.Clamp(item.X, 0, 1);
        var y = item is null ? 0 : Math.Clamp(item.Y, 0, 1);
        var w = item is null ? 1 : Math.Clamp(item.W, 0, 1 - x);
        var h = item is null ? 1 : Math.Clamp(item.H, 0, 1 - y);

        var card = new System.Windows.Shapes.Rectangle
        {
            Margin = new Thickness(
                x * thumbWidth,
                y * thumbHeight,
                (1 - x - w) * thumbWidth,
                (1 - y - h) * thumbHeight),
            StrokeThickness = 1,
        };
        card.SetResourceReference(System.Windows.Shapes.Rectangle.FillProperty, "AccentSubtleBrush");
        card.SetResourceReference(System.Windows.Shapes.Rectangle.StrokeProperty, "AccentForegroundBrush");
        screen.Child = card;
        return screen;
    }

    /// <summary>列数下拉：自动（0）或固定列数；历史设置里的其它列数也补一项，不静默丢。</summary>
    private void SelectColumns(int value)
    {
        var match = ColumnsBox.Items
            .OfType<ColumnsChoice>()
            .FirstOrDefault(c => c.Value == value);

        if (match is null && value > 0)
        {
            match = new ColumnsChoice($"{value} 列", value);
            ColumnsBox.Items.Add(match);
        }

        ColumnsBox.SelectedItem = match ?? ColumnsBox.Items[0];
    }

    private void OnEditLayout(object sender, RoutedEventArgs e)
    {
        _context.EditLayout?.Invoke();
    }

    private void OnRestoreDefaultDashboard(object sender, RoutedEventArgs e)
    {
        if (_context.RestoreDefaultDashboard is not { } restore)
        {
            return;
        }

        var defaults = CardAppearance.Defaults;
        var answer = Dialogs.Confirm(
            this,
            "恢复默认仪表盘？\n\n" +
            "会立即改动：\n" +
            "· 卡片位置与尺寸改成默认布局\n" +
            $"· 卡片外观回到 {defaults.OpacityPercent}% 不透明度 / {defaults.BlurPx}px 模糊 / " +
            $"{(defaults.Border ? "显示" : "隐藏")}外框线 / 智能卡片底色{(defaults.SmartColor ? "开" : "关")}\n" +
            "· 内置插件的顺序与启用状态恢复默认\n\n" +
            "保留：当前壁纸、其他插件的启用状态。\n\n" +
            "确定后立即生效并保存（当前其他页面里没保存的改动也会一并保存）。",
            "恢复默认仪表盘");

        if (answer)
        {
            restore();
        }
    }

    private void OnResetLayout(object sender, RoutedEventArgs e)
    {
        var answer = Dialogs.Confirm(this, "重置为网格布局？自定义的卡片位置会被清空（点「保存」后生效）。", "重置布局");

        if (!answer)
        {
            return;
        }

        _pendingMode = LayoutModes.Grid;
        _pendingLayout = new List<LayoutItem>();
        RefreshLayoutSummary();
    }

    /// <summary>列数下拉项（0 = 自动）。</summary>
    private sealed class ColumnsChoice
    {
        public ColumnsChoice(string label, int value)
        {
            Label = label;
            Value = value;
        }

        public string Label { get; }

        public int Value { get; }

        /// <inheritdoc />
        public override string ToString() => Label;
    }
}
