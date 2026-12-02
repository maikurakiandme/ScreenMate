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
using ScreenMate.Core.Tray;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘信息区（宿主自绘的 WPF 窗口）——宿主能力，插件只提供内容（docs/design/25）。
///
/// <para><b>视觉基准是系统托盘气泡</b>（悬停任务栏图标时 Windows 自己弹的那个）：
/// 系统级 Acrylic 材质 + DWM 圆角 + DWM 阴影 + 约 88% 的浅色遮罩。
/// 实测（2880×1800 @200%）：气泡底边距容器顶边 7px、圆角 ≈8px、
/// 白底 88% 覆盖（压在深色窗口上读数 217，压在浅色壁纸上是 242 → alpha≈0.88）。</para>
///
/// <para><b>实现约束</b>：<c>AllowsTransparency</c> 必须关掉 —— 分层窗口不支持系统 backdrop，
/// 圆角由 DWM 裁剪、阴影也由 DWM 给。</para>
///
/// <para>排版：分区 → 分区标题行 + 条目行；条目行四列（进度条 / 百分比 / 标签 / 右侧文本），
/// 列宽由 Grid 按内容统一计算 → 所有分区的条目在这几列上严格对齐。</para>
/// </summary>
public sealed partial class TrayInfoWindow : Window
{
    /// <summary>进度条列宽（DIP；固定宽度 → 所有行的条起止点一致）。</summary>
    private const double BarWidth = 92;

    /// <summary>条的高度。</summary>
    private const double BarHeight = 6;

    /// <summary>列间距。</summary>
    private const double ColumnGap = 14;

    /// <summary>行间距。</summary>
    private const double RowGap = 6;

    private string _modeLine = "ScreenMate";
    private IReadOnlyList<TrayInfoSection> _sections = Array.Empty<TrayInfoSection>();

    /// <summary>当前配色（跟随系统浅色/深色）。</summary>
    private Palette _palette = Palette.Dark;

    /// <summary>系统 backdrop（Acrylic）是否可用（Win11 22H2+）。</summary>
    private bool _systemBackdrop;

    public TrayInfoWindow()
    {
        InitializeComponent();

        // SourceInitialized 必须在第一次 Show 之前挂上：扩展样式、圆角、系统材质都在这里设。
        // （v1.7.1 的旧窗口忘了挂 → 扩展样式与材质全都没生效，docs/design/25）
        SourceInitialized += OnSourceInitialized;

        ApplyTheme();
    }

    /// <summary>按系统主题重刷配色（主题变了会调）。</summary>
    private void ApplyTheme()
    {
        _palette = Palette.For(SystemTheme.IsLight);
        Card.Background = _palette.Card;
        Card.BorderBrush = _palette.Border;
        Card.BorderThickness = _palette.BorderThickness;
        Rebuild();
    }

    /// <summary>一套配色（深色 / 浅色）。</summary>
    private sealed class Palette
    {
        public required Brush Card { get; init; }
        public required Brush Border { get; init; }
        public required Thickness BorderThickness { get; init; }
        public required Brush Header { get; init; }
        public required Brush Text { get; init; }
        public required Brush Muted { get; init; }
        public required Brush Track { get; init; }
        public required Brush Low { get; init; }
        public required Brush LowRow { get; init; }
        public required Brush Error { get; init; }
        public required Brush DefaultAccent { get; init; }

        /// <summary>浅色：白底 88%（压在 Acrylic 上 ≈ 系统气泡观感）。</summary>
        public static Palette Light { get; } = new()
        {
            Card = Freeze(new SolidColorBrush(Color.FromArgb(0xE0, 0xFF, 0xFF, 0xFF))),
            Border = Freeze(new SolidColorBrush(Color.FromArgb(0x14, 0x00, 0x00, 0x00))),
            BorderThickness = new Thickness(1),
            Header = Freeze(new SolidColorBrush(Color.FromRgb(0x5E, 0x5E, 0x5E))),
            Text = Freeze(new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x1F))),
            Muted = Freeze(new SolidColorBrush(Color.FromRgb(0x5E, 0x5E, 0x5E))),
            Track = Freeze(new SolidColorBrush(Color.FromArgb(0x1F, 0x00, 0x00, 0x00))),
            Low = Freeze(new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B))),
            LowRow = Freeze(new SolidColorBrush(Color.FromArgb(0x14, 0xE2, 0x3B, 0x2E))),
            Error = Freeze(new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B))),
            DefaultAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x6E, 0x74, 0x7D))),
        };

        /// <summary>深色：近黑底 88%（压在 Acrylic 上 ≈ 系统深色气泡观感）。</summary>
        public static Palette Dark { get; } = new()
        {
            Card = Freeze(new SolidColorBrush(Color.FromArgb(0xE0, 0x1C, 0x1C, 0x1C))),
            Border = Freeze(new SolidColorBrush(Color.FromArgb(0x16, 0xFF, 0xFF, 0xFF))),
            BorderThickness = new Thickness(1),
            Header = Freeze(new SolidColorBrush(Color.FromRgb(0xA6, 0xA6, 0xA6))),
            Text = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF))),
            Muted = Freeze(new SolidColorBrush(Color.FromRgb(0xC5, 0xC5, 0xC5))),
            Track = Freeze(new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF))),
            Low = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x82, 0x72))),
            LowRow = Freeze(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0x5A, 0x4A))),
            Error = Freeze(new SolidColorBrush(Color.FromRgb(0xFF, 0x8A, 0x80))),
            DefaultAccent = Freeze(new SolidColorBrush(Color.FromRgb(0x9A, 0xA2, 0xAC))),
        };

        public static Palette For(bool light) => light ? Light : Dark;
    }

    /// <summary>设置浮窗内容（模式行 + 分区）。</summary>
    public void SetContent(string modeLine, IReadOnlyList<TrayInfoSection> sections)
    {
        _modeLine = modeLine;
        _sections = sections;

        Rebuild();
    }

    /// <summary>显示并锚定在托盘图标正上方（图标矩形 / 锚点 = 物理像素）。</summary>
    internal void ShowNear(NativeMethods.RECT iconRect, TrayIconLocator.TrayAnchor anchor, int anchorTop)
    {
        if (!IsVisible)
        {
            Show();

            // 刚 Show 时还没走完布局，窗口尺寸不是真值 → 下一轮再定位。
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(() => PositionNear(iconRect, anchor, anchorTop)));
            return;
        }

        PositionNear(iconRect, anchor, anchorTop);
    }

    /// <summary>预览模式：摆在屏幕中央（--tray-preview）。</summary>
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

        ApplySystemBackdrop(hwnd);

        // 阴影：窗口背景是透明的（非分层）→ DWM 不会自己画阴影。
        // 把 DWM 边框扩 1px 到客户区，阴影就回来了（经典的 Win32 做法）。
        var margins = new NativeMethods.MARGINS { cxLeftWidth = 1, cxRightWidth = 1, cyTopHeight = 1, cyBottomHeight = 1 };
        NativeMethods.DwmExtendFrameIntoClientArea(hwnd, ref margins);

        // 跟随系统浅色/深色主题（Windows 切换主题时会发 WM_SETTINGCHANGE / WM_THEMECHANGED）。
        SystemTheme.Watch(hwnd);
        SystemTheme.Changed -= OnSystemThemeChanged;
        SystemTheme.Changed += OnSystemThemeChanged;
    }

    /// <summary>
    /// 打开系统级材质（Acrylic）+ 圆角 + 阴影。
    ///
    /// <para>Win11 22H2+ 用 <c>DWMWA_SYSTEMBACKDROP_TYPE = Transient</c>（亚克力）；
    /// 更早的 Windows 没有这个属性 → 读回校验失败就当没有系统材质，
    /// 卡片靠自己的半透明底色兜底（观感差一点，但不会变成黑块）。</para>
    /// </summary>
    private void ApplySystemBackdrop(IntPtr hwnd)
    {
        var backdrop = NativeMethods.DWMSBT_TRANSIENTWINDOW;
        var hr = NativeMethods.DwmSetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE,
            ref backdrop,
            sizeof(int));

        // 读回校验：属性写进去了才算生效（老系统会直接失败）。
        _systemBackdrop = hr == 0
            && NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, out var current, sizeof(int)) == 0
            && current == NativeMethods.DWMSBT_TRANSIENTWINDOW;

        if (_systemBackdrop)
        {
            var corner = NativeMethods.DWMWCP_ROUND;
            NativeMethods.DwmSetWindowAttribute(
                hwnd,
                NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE,
                ref corner,
                sizeof(int));
        }

        ApplyDarkMode(hwnd);
    }

    /// <summary>窗口整体用深色还是浅色（决定系统 Acrylic 是深是浅，也决定卡片底色）。</summary>
    private void ApplyDarkMode(IntPtr hwnd)
    {
        var dark = SystemTheme.IsLight ? 0 : 1;
        NativeMethods.DwmSetWindowAttribute(
            hwnd,
            NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE,
            ref dark,
            sizeof(int));
    }

    private void OnSystemThemeChanged()
    {
        ApplyTheme();

        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            ApplyDarkMode(hwnd);
        }
    }

    /// <summary>
    /// 把浮窗锚到托盘图标正上方：水平居中于图标，<b>底边贴在锚点上方</b>。
    ///
    /// <para>锚点与间距都是实测系统气泡得出的（docs/design/25）：
    /// 图标在溢出区时底边 = 图标顶边 − 14 DIP（系统气泡实测就是 28 物理 px @200%）；
    /// 图标在任务栏可见区时底边 = 任务栏顶边 − 4 DIP（就贴在任务栏上方）。
    /// v1.7.1 用的是「图标顶边 − 12 DIP」→ 位置与系统对不上（用户反馈「比系统低一点」）。</para>
    /// </summary>
    private void PositionNear(NativeMethods.RECT iconRect, TrayIconLocator.TrayAnchor anchor, int anchorTop)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !TryGetPhysicalSize(hwnd, out var width, out var height))
        {
            return;
        }

        var work = WorkAreaOf(new NativeMethods.POINT { X = iconRect.Left, Y = iconRect.Top });

        // 水平：以图标中心为轴居中（与系统气泡一致）。
        var x = iconRect.Left + (((iconRect.Right - iconRect.Left) - width) / 2);
        if (x < work.Left)
        {
            x = work.Left + 8;
        }
        else if (x + width > work.Right)
        {
            x = work.Right - width - 8;
        }

        // 垂直：底边 = 锚点 − 间距。
        var gapDip = anchor == TrayIconLocator.TrayAnchor.Taskbar ? 4 : 14;
        var gap = (int)Math.Round(gapDip * DpiScale(hwnd));
        var y = anchorTop - gap - height;

        if (y < work.Top)
        {
            // 顶到屏幕边了就退到锚点下面（总比盖住任务栏强）。
            y = Math.Min(anchorTop + 8, work.Bottom - height - 8);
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

    /// <summary>窗口所在显示器的缩放比（1.0 = 100%）。</summary>
    private static double DpiScale(IntPtr hwnd)
    {
        var dpi = NativeMethods.GetDpiForWindow(hwnd);
        return dpi <= 0 ? 1.0 : dpi / 96.0;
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

    // ---- 渲染 -----------------------------------------------------------------

    /// <summary>重建整个内容（标题行 + 分区 + 错误行）。</summary>
    private void Rebuild()
    {
        Root.Children.Clear();

        // 标题行：模式行（宿主自己的）。
        var header = new Grid();
        header.Children.Add(new TextBlock
        {
            Text = _modeLine,
            FontSize = 11.5,
            Foreground = _palette.Header,
            TextTrimming = TextTrimming.CharacterEllipsis,
            VerticalAlignment = VerticalAlignment.Center,
        });

        Root.Children.Add(header);

        var hasSections = _sections.Count > 0;
        if (hasSections)
        {
            Root.Children.Add(new Rectangle
            {
                Height = 1,
                Fill = _palette.Border,
                Margin = new Thickness(0, 8, 0, 8),
            });
        }

        if (hasSections)
        {
            foreach (var section in _sections)
            {
                Root.Children.Add(BuildSection(section));
            }
        }
    }

    /// <summary>一个分区 = 标题行 + 条目表（列宽在全部分区之间共享 → 严格对齐）。</summary>
    private FrameworkElement BuildSection(TrayInfoSection section)
    {
        var panel = new StackPanel();
        var first = true;

        if (!string.IsNullOrWhiteSpace(section.Title) || !string.IsNullOrWhiteSpace(section.Icon))
        {
            var title = new Grid();
            var left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // 品牌色圆点（与副屏卡片一致）：无进度条的分区也能看出品牌色。
            var accentBrush = AccentBrush(section);
            if (accentBrush is not null)
            {
                left.Children.Add(new Ellipse
                {
                    Width = 6,
                    Height = 6,
                    Fill = accentBrush,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 7, 0),
                });
            }

            if (!string.IsNullOrWhiteSpace(section.Icon))
            {
                left.Children.Add(new TextBlock
                {
                    Text = section.Icon,
                    FontSize = 12,
                    Margin = new Thickness(0, 0, 6, 0),
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            left.Children.Add(new TextBlock
            {
                Text = section.Title,
                FontSize = 12,
                Foreground = _palette.Text,
                VerticalAlignment = VerticalAlignment.Center,
            });

            title.Children.Add(left);

            if (!string.IsNullOrWhiteSpace(section.Note))
            {
                title.Children.Add(new TextBlock
                {
                    Text = section.Note,
                    HorizontalAlignment = HorizontalAlignment.Right,
                    FontSize = 11,
                    Foreground = _palette.Muted,
                    VerticalAlignment = VerticalAlignment.Center,
                });
            }

            panel.Children.Add(title);
            first = false;
        }

        var table = BuildTable(section);
        if (!first)
        {
            table.Margin = new Thickness(0, 4, 0, 0);
        }

        panel.Children.Add(table);

        if (!string.IsNullOrWhiteSpace(section.Error))
        {
            panel.Children.Add(new TextBlock
            {
                Text = section.Error!.Trim(),
                FontSize = 11.5,
                Foreground = _palette.Error,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 2, 0, 2),
            });
        }

        return panel;
    }

    /// <summary>条目的四列表（进度条 / 百分比 / 标签 / 右侧文本）。</summary>
    private Grid BuildTable(TrayInfoSection section)
    {
        var grid = new Grid();

        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(BarWidth + ColumnGap) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var rowIndex = 0;

        foreach (var entry in section.Entries)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            var index = rowIndex++;

            // 低额度：整行淡红底（底板先加 → 渲染在单元格下面，不影响列对齐）。
            if (entry.Low || section.Low)
            {
                var tint = new Border
                {
                    CornerRadius = new CornerRadius(5),
                    Background = _palette.LowRow,
                    Margin = new Thickness(-6, 1, -6, 0),
                };
                Grid.SetColumn(tint, 0);
                Grid.SetColumnSpan(tint, 4);
                Grid.SetRow(tint, index);
                grid.Children.Add(tint);
            }

            AddCell(grid, CreateBar(entry, section), 0, index, gapRight: true);
            AddCell(grid, CreatePercent(entry), 1, index, gapRight: true, alignRight: true);
            AddCell(grid, CreateLabel(entry.SafeLabel), 2, index, gapRight: true);
            AddCell(grid, CreateLabel(entry.Text ?? string.Empty), 3, index);
        }

        return grid;
    }

    private void AddCell(Grid grid, FrameworkElement element, int column, int row, bool gapRight = false, bool alignRight = false)
    {
        Grid.SetColumn(element, column);
        Grid.SetRow(element, row);
        element.Margin = new Thickness(0, RowGap, gapRight ? ColumnGap : 0, 0);
        if (alignRight && element is TextBlock block)
        {
            block.HorizontalAlignment = HorizontalAlignment.Right;
            block.TextAlignment = TextAlignment.Right;
        }

        grid.Children.Add(element);
    }

    /// <summary>连续细条：长度严格等于百分比（不会因为字形宽度不同而抖动）。</summary>
    private FrameworkElement CreateBar(TrayInfoEntry entry, TrayInfoSection section)
    {
        var percent = entry.Percent is null ? 0 : Math.Clamp(entry.Percent.Value, 0, 100);

        var grid = new Grid
        {
            Width = BarWidth,
            Height = BarHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
        };

        if (entry.Percent is null)
        {
            // 纯文本条目：不画条（画一条空轨道很奇怪）。
            return grid;
        }

        grid.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(BarHeight / 2),
            Background = _palette.Track,
        });

        grid.Children.Add(new Border
        {
            CornerRadius = new CornerRadius(BarHeight / 2),
            Height = BarHeight,
            HorizontalAlignment = HorizontalAlignment.Left,
            Width = Math.Max(0, BarWidth * percent / 100),
            Background = BarBrushFor(section),
        });

        return grid;
    }

    /// <summary>分区的品牌色（纯色；有渐变终点时也用主色做圆点，与副屏一致）。</summary>
    private Brush? AccentBrush(TrayInfoSection section)
    {
        if (string.IsNullOrWhiteSpace(section.Accent)
            || !TrayProviderTheme.TryParseHex(section.Accent, out var r, out var g, out var b))
        {
            return null;
        }

        return Freeze(new SolidColorBrush(Color.FromRgb(r, g, b)));
    }

    /// <summary>
    /// 进度条的颜色：**与副屏卡片同源**（插件 manifest 的 theme）。
    /// 有渐变终点就是渐变（副屏怎么画，这里就怎么画），没有就是纯色。
    /// </summary>
    private Brush BarBrushFor(TrayInfoSection section)
    {
        var accent = section.Accent;
        if (string.IsNullOrWhiteSpace(accent))
        {
            return _palette.DefaultAccent;
        }

        if (!TrayProviderTheme.TryParseHex(accent, out var r, out var g, out var b))
        {
            return _palette.DefaultAccent;
        }

        if (!string.IsNullOrWhiteSpace(section.AccentTo)
            && TrayProviderTheme.TryParseHex(section.AccentTo, out var r2, out var g2, out var b2))
        {
            var gradient = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0.5),
                EndPoint = new Point(1, 0.5),
            };
            gradient.GradientStops.Add(new GradientStop(Color.FromRgb(r, g, b), 0));
            gradient.GradientStops.Add(new GradientStop(Color.FromRgb(r2, g2, b2), 1));
            return Freeze(gradient);
        }

        return Freeze(new SolidColorBrush(Color.FromRgb(r, g, b)));
    }

    private FrameworkElement CreatePercent(TrayInfoEntry entry)
    {
        if (entry.Percent is null)
        {
            // 纯文本条目：没有进度就没有百分比 → 这一格空着，但列宽仍由其它行决定（对齐不飘）。
            return new TextBlock { Text = string.Empty, FontSize = 12.5 };
        }

        return new TextBlock
        {
            Text = TrayInfoText.FormatPercent(entry.Percent),
            FontSize = 12.5,
            Foreground = entry.Low ? _palette.Low : _palette.Text,
            MinWidth = 34,
            TextAlignment = TextAlignment.Right,
        };
    }

    private FrameworkElement CreateLabel(string text) =>
        new TextBlock
        {
            Text = text,
            FontSize = 12.5,
            Foreground = _palette.Text,
            VerticalAlignment = VerticalAlignment.Center,
        };

    // ---- 颜色工具 -------------------------------------------------------------

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
