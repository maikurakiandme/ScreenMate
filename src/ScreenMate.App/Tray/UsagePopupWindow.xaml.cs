using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using ScreenMate.App.Interop;
using ScreenMate.Core.Usage;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘用量浮窗（宿主自绘的 WPF 窗口）。
///
/// <para>为什么不用系统 tooltip：托盘提示是 shell 画的**纯文本**（szTip），字体固定为系统 UI 字体
/// （比例字体）、列宽不可控 → 实心/空心块宽度不一致、百分比位数不同、厂商名长度不同，
/// 三类「对不齐」都是这个限制的必然结果（docs/design/24 有实测数据）。
/// 自绘窗口用 Grid 分列，列宽按内容像素计算 → 每一段都严格对齐。</para>
///
/// <para>行为约定：</para>
/// <list type="bullet">
/// <item>不抢焦点（WS_EX_NOACTIVATE）、不进任务栏/Alt+Tab（WS_EX_TOOLWINDOW）、
/// 鼠标点击穿透（WS_EX_TRANSPARENT）—— 不能挡住底下的托盘图标；</item>
/// <item>锚定在**托盘图标正上方**（右对齐图标右缘），像系统提示那样；</item>
/// <item>显隐由 <see cref="TrayIconController"/> 按「光标是否在图标上」控制；</item>
/// <item>只用展示逻辑；每格显示什么由 Core 的 <see cref="UsageRow"/> 决定。</item>
/// </list>
/// </summary>
public sealed partial class UsagePopupWindow : Window
{
    /// <summary>进度条列宽（DIP；固定宽度 → 所有行的条起止点一致）。</summary>
    private const double BarWidth = 92;

    /// <summary>条的高度。</summary>
    private const double BarHeight = 6;

    /// <summary>列间距。</summary>
    private const double ColumnGap = 14;

    /// <summary>行间距。</summary>
    private const double RowGap = 7;

    private static readonly Brush TextBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xE9, 0xED, 0xF3)));
    private static readonly Brush ErrorBrush = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80)));

    /// <summary>厂商主题色 → 渐变（与插件 JS 的品牌色一致；不随系统主题变）。</summary>
    private static readonly Dictionary<string, Brush> BrandBarBrushes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["#FF6452"] = Freeze(Gradient("#FF8B6C", "#B23A2E")),
        ["#FB8147"] = Freeze(Gradient("#FFA570", "#C05A28")),
    };

    private static readonly Brush DefaultBarBrush = Freeze(Gradient("#7C8794", "#4E5764"));

    private string _modeLine = "ScreenMate";
    private IReadOnlyList<UsageRow> _rows = Array.Empty<UsageRow>();
    private IReadOnlyList<string> _errors = Array.Empty<string>();
    private string? _staleNote;

    /// <summary>当前配色（跟随系统浅色/深色）。</summary>
    private Palette _palette = Palette.Dark;

    public UsagePopupWindow()
    {
        InitializeComponent();
        ApplyTheme();
    }

    /// <summary>按系统主题重刷配色（主题变了会调）。</summary>
    private void ApplyTheme()
    {
        _palette = Palette.For(SystemTheme.IsLight);
        Card.Background = _palette.Card;
        Card.BorderBrush = _palette.Border;
        Divider.Fill = _palette.Divider;
        RebuildTable();
    }

    /// <summary>一套配色（深色 / 浅色）。</summary>
    private sealed class Palette
    {
        public required Brush Card { get; init; }
        public required Brush Border { get; init; }
        public required Brush Divider { get; init; }
        public required Brush Header { get; init; }
        public required Brush Text { get; init; }
        public required Brush Track { get; init; }
        public required Brush Low { get; init; }
        public required Brush LowRow { get; init; }
        public required Brush Error { get; init; }

        public static Palette Dark { get; } = new()
        {
            Card = Freeze(new SolidColorBrush(Color.FromArgb(0xFF, 0x1B, 0x20, 0x28))),
            Border = Freeze(new SolidColorBrush(Color.FromArgb(0x26, 0xFF, 0xFF, 0xFF))),
            Divider = Freeze(new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF))),
            Header = Freeze(new SolidColorBrush(Color.FromRgb(0x8E, 0x99, 0xA6))),
            Text = Freeze(new SolidColorBrush(Color.FromRgb(0xE9, 0xED, 0xF3))),
            Track = Freeze(new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF))),
            Low = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x82, 0x72))),
            LowRow = Freeze(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0x5A, 0x4A))),
            Error = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80))),
        };

        public static Palette Light { get; } = new()
        {
            Card = Freeze(new SolidColorBrush(Color.FromArgb(0xFF, 0xFF, 0xFF, 0xFF))),
            Border = Freeze(new SolidColorBrush(Color.FromArgb(0x22, 0x1F, 0x29, 0x33))),
            Divider = Freeze(new SolidColorBrush(Color.FromArgb(0x1F, 0x1F, 0x29, 0x33))),
            Header = Freeze(new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80))),
            Text = Freeze(new SolidColorBrush(Color.FromRgb(0x1F, 0x29, 0x33))),
            Track = Freeze(new SolidColorBrush(Color.FromArgb(0x1F, 0x1F, 0x29, 0x33))),
            Low = Freeze(new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B))),
            LowRow = Freeze(new SolidColorBrush(Color.FromArgb(0x14, 0xE2, 0x3B, 0x2E))),
            Error = Freeze(new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B))),
        };

        public static Palette For(bool light) => light ? Light : Dark;
    }

    /// <summary>设置浮窗内容（模式行 + 用量行 + 错误 + 旧数据标记）。</summary>
    public void SetContent(
        string modeLine,
        IReadOnlyList<UsageRow> rows,
        IReadOnlyList<string> errors,
        string? staleNote)
    {
        _modeLine = modeLine;
        _rows = rows;
        _errors = errors;
        _staleNote = staleNote;

        HeaderText.Text = modeLine;
        HeaderText.Foreground = _palette.Header;
        StaleText.Text = staleNote ?? string.Empty;
        StaleText.Foreground = _palette.Low;
        RebuildTable();
    }

    /// <summary>显示并锚定在托盘图标正上方（图标矩形 = 物理像素）。</summary>
    public void ShowNear(int iconLeft, int iconTop, int iconRight, int iconBottom)
    {
        if (!IsVisible)
        {
            Show();

            // 刚 Show 时还没走完布局，窗口尺寸不是真值 → 下一轮再定位。
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => PositionNear(iconLeft, iconTop, iconRight, iconBottom)));
            return;
        }

        PositionNear(iconLeft, iconTop, iconRight, iconBottom);
    }

    /// <summary>预览模式：摆在屏幕中央（--usage-preview）。</summary>
    public void ShowPreview()
    {
        if (!IsVisible)
        {
            Show();
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(PositionAtCenter));
            return;
        }

        PositionAtCenter();
    }

    /// <summary>立即隐藏。</summary>
    public void HideNow()
    {
        if (IsVisible)
        {
            Hide();
        }
    }

    /// <summary>点是否在浮窗内（含余量）——用于「鼠标移上去时别把浮窗收了」。</summary>
    public bool ContainsPoint(int x, int y, int margin)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        return x >= rect.Left - margin
            && x <= rect.Right + margin
            && y >= rect.Top - margin
            && y <= rect.Bottom + margin;
    }

    // ---- Win32 ----------------------------------------------------------------

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var ex = NativeMethods.GetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        ex |= (long)(NativeMethods.WS_EX_NOACTIVATE
            | NativeMethods.WS_EX_TOOLWINDOW
            | NativeMethods.WS_EX_TRANSPARENT);
        NativeMethods.SetWindowLongPtr(hwnd, NativeMethods.GWL_EXSTYLE, new IntPtr(ex));

        // 跟随系统浅色/深色主题（Windows 切换主题时会发 WM_SETTINGCHANGE / WM_THEMECHANGED）。
        SystemTheme.Watch(hwnd);
        SystemTheme.Changed -= OnSystemThemeChanged;
        SystemTheme.Changed += OnSystemThemeChanged;
    }

    private void OnSystemThemeChanged() => ApplyTheme();

    /// <summary>把浮窗锚到托盘图标**正上方**（水平居中于图标，像系统提示那样）。</summary>
    private void PositionNear(int iconLeft, int iconTop, int iconRight, int iconBottom)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !TryGetPhysicalSize(hwnd, out var width, out var height))
        {
            return;
        }

        var work = WorkAreaOf(new NativeMethods.POINT { X = iconLeft, Y = iconTop });

        // 水平：以图标中心为轴居中。
        var x = iconLeft + (((iconRight - iconLeft) - width) / 2);
        if (x < work.Left)
        {
            x = work.Left + 8;
        }
        else if (x + width > work.Right)
        {
            x = work.Right - width - 8;
        }

        var y = iconTop - height - 12;
        if (y < work.Top)
        {
            y = Math.Min(iconBottom + 12, work.Bottom - height - 8);
        }

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            x,
            y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    private void PositionAtCenter()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !TryGetPhysicalSize(hwnd, out var width, out var height))
        {
            return;
        }

        // 预览摆在**主屏**中央（不跟随光标所在的屏）。
        var work = WorkAreaOf(new NativeMethods.POINT { X = 0, Y = 0 });

        var x = work.Left + ((work.Right - work.Left) - width) / 2;
        var y = work.Top + ((work.Bottom - work.Top) - height) / 2;

        NativeMethods.SetWindowPos(
            hwnd,
            NativeMethods.HWND_TOPMOST,
            x,
            y,
            0,
            0,
            NativeMethods.SWP_NOSIZE | NativeMethods.SWP_NOACTIVATE | NativeMethods.SWP_SHOWWINDOW);
    }

    /// <summary>
    /// 取窗口当前的**物理像素**尺寸（GetWindowRect 是系统值，不受 WPF 的 DIP 换算影响）。
    /// 必须在布局跑完之后调用，否则拿到的是未布局的尺寸。
    /// </summary>
    private static bool TryGetPhysicalSize(IntPtr hwnd, out int width, out int height)
    {
        width = 0;
        height = 0;

        if (!NativeMethods.GetWindowRect(hwnd, out var rect))
        {
            return false;
        }

        width = rect.Right - rect.Left;
        height = rect.Bottom - rect.Top;
        return width > 0 && height > 0;
    }

    private static NativeMethods.RECT WorkAreaOf(NativeMethods.POINT point)
    {
        var monitor = NativeMethods.MonitorFromPoint(point, NativeMethods.MONITOR_DEFAULTTONEAREST);
        var info = new NativeMethods.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<NativeMethods.MONITORINFO>() };
        return NativeMethods.GetMonitorInfo(monitor, ref info) ? info.rcWork : new NativeMethods.RECT();
    }

    // ---- 表格渲染 -------------------------------------------------------------

    private void RebuildTable()
    {
        Table.Children.Clear();
        Table.RowDefinitions.Clear();

        var rowIndex = 0;

        foreach (var row in _rows)
        {
            Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var index = rowIndex++;

            // 低额度：整行淡红底（品牌色本身就是橙红，只换颜色不够醒目）。
            // 底板先加 → 渲染在单元格下面，不影响列对齐。
            if (row.IsLow)
            {
                var tint = new Border
                {
                    CornerRadius = new CornerRadius(6),
                    Background = _palette.LowRow,
                    Margin = new Thickness(-6, 2, -6, 0),
                };
                Grid.SetColumn(tint, 0);
                Grid.SetColumnSpan(tint, 5);
                Grid.SetRow(tint, index);
                Table.Children.Add(tint);
            }

            AddCell(CreateBar(row), 0, index, gapRight: true);
            AddCell(CreatePercent(row), 1, index, gapRight: true, alignRight: true);
            AddCell(CreateVendor(row), 2, index, gapRight: true);
            AddCell(CreateLabel(row.WindowLabel), 3, index, gapRight: true);
            AddCell(CreateLabel(row.ResetText ?? string.Empty), 4, index);
        }

        foreach (var error in _errors)
        {
            if (string.IsNullOrWhiteSpace(error))
            {
                continue;
            }

            Table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var text = new TextBlock
            {
                Text = error.Trim(),
                FontSize = 11.5,
                Foreground = _palette.Error,
                TextWrapping = TextWrapping.Wrap,
            };
            Grid.SetColumn(text, 0);
            Grid.SetColumnSpan(text, 5);
            Grid.SetRow(text, rowIndex);
            text.Margin = new Thickness(0, RowGap, 0, 0);
            Table.Children.Add(text);
            rowIndex++;
        }
    }

    private void AddCell(FrameworkElement element, int column, int row, bool gapRight = false, bool alignRight = false)
    {
        Grid.SetColumn(element, column);
        Grid.SetRow(element, row);
        element.Margin = new Thickness(0, RowGap, gapRight ? ColumnGap : 0, 0);
        if (alignRight && element is TextBlock block)
        {
            block.HorizontalAlignment = HorizontalAlignment.Right;
            block.TextAlignment = TextAlignment.Right;
        }

        Table.Children.Add(element);
    }

    /// <summary>连续渐变细条（不是方块）：长度严格等于百分比，长度与填充方式都不会「跳动」。</summary>
    private FrameworkElement CreateBar(UsageRow row)
    {
        var percent = row.UsedPercent is null ? 0 : Math.Clamp(row.UsedPercent.Value, 0, 100);

        var grid = new Grid
        {
            Width = BarWidth,
            Height = BarHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var track = new Border
        {
            CornerRadius = new CornerRadius(BarHeight / 2),
            Background = _palette.Track,
        };

        var fill = new Border
        {
            CornerRadius = new CornerRadius(BarHeight / 2),
            Height = BarHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = Math.Max(0, BarWidth * percent / 100),
            Background = BarBrushFor(row),
        };

        grid.Children.Add(track);
        grid.Children.Add(fill);

        return grid;
    }

    private static Brush BarBrushFor(UsageRow row)
    {
        // 低额度也用厂商官方主题色（与副屏卡片一致）——低额度靠**整行淡红底 + 红色百分比**强调，
        // 进度条保持品牌色，不改成红色（红条容易被读成「另一家厂商」）。
        if (row.BrandColor is { Length: > 0 } brand && BrandBarBrushes.TryGetValue(brand, out var brush))
        {
            return brush;
        }

        return DefaultBarBrush;
    }

    private FrameworkElement CreatePercent(UsageRow row)
    {
        var block = new TextBlock
        {
            Text = TrayUsageFormatter.FormatPercent(row.UsedPercent),
            FontSize = 12.5,
            Foreground = row.IsLow ? _palette.Low : _palette.Text,
            MinWidth = 34,
            TextAlignment = TextAlignment.Right,
        };

        return block;
    }

    private FrameworkElement CreateVendor(UsageRow row)
    {
        var panel = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };

        var dot = new Ellipse
        {
            Width = 6,
            Height = 6,
            VerticalAlignment = VerticalAlignment.Center,
            Fill = DotBrushFor(row),
        };

        panel.Children.Add(dot);
        panel.Children.Add(new TextBlock
        {
            Text = row.ProviderName,
            FontSize = 12.5,
            Foreground = _palette.Text,
            Margin = new Thickness(6, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        });

        return panel;
    }

    private FrameworkElement CreateLabel(string text) =>
        new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            Foreground = _palette.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };

    private Brush DotBrushFor(UsageRow row)
    {
        // 圆点也是厂商标识 → 始终用厂商色（低额度不改成红色）。
        return row.BrandColor is { Length: > 0 } brand && TryParseColor(brand, out var color)
            ? Freeze(new SolidColorBrush(color))
            : _palette.Text;
    }

    // ---- 颜色工具 -------------------------------------------------------------

    private static bool TryParseColor(string hex, out Color color)
    {
        color = default;
        var text = hex.TrimStart('#');
        if (text.Length != 6 || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        color = Color.FromRgb(
            (byte)((value >> 16) & 0xFF),
            (byte)((value >> 8) & 0xFF),
            (byte)(value & 0xFF));
        return true;
    }

    private static Brush Gradient(string from, string to)
    {
        var brush = new LinearGradientBrush
        {
            StartPoint = new Point(0, 0.5),
            EndPoint = new Point(1, 0.5),
        };

        brush.GradientStops.Add(new GradientStop(Parse(from), 0));
        brush.GradientStops.Add(new GradientStop(Parse(to), 1));
        return brush;
    }

    private static Color Parse(string hex) =>
        TryParseColor(hex, out var color) ? color : Colors.Gray;

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
