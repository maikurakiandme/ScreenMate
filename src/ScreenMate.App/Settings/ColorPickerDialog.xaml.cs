using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using ScreenMate.Core.Themes;
using Window = System.Windows.Window;

namespace ScreenMate.App.Settings;

/// <summary>
/// Fluent 选色器（2026-12-12，替代 Win32 <c>ColorDialog</c> —— 系统取色窗是 Win32 视觉，
/// 与我们的 Fluent 设计系统完全不搭；用户要求产品「高品质、和谐统一」）。
///
/// <para>交互：色域（饱和度 × 明度）+ 色相条 + 颜色值输入（<c>#RRGGBB</c>）三向联动。
/// 渐变是内容色（用户正在挑的颜色），运行时生成 —— XAML 里不写颜色字面量（docs/design/40 门禁）。
/// HSV ↔ RGB 换算在 Core 的 <see cref="ColorMath" />（纯函数，有单测）。</para>
/// </summary>
public partial class ColorPickerDialog : Window
{
    // 色域与色相条的尺寸（选色器画布尺寸，非间距体系；与 token 无关联）。
    private const double SvWidth = 280;
    private const double SvHeight = 160;
    private const double HueWidth = 24;
    private const double MarkerSize = 12;

    private double _hue;
    private double _saturation;
    private double _value;
    private bool _syncing;

    /// <param name="initial">当前颜色（决定打开时的初始位置）。</param>
    public ColorPickerDialog(ThemeColor initial)
    {
        InitializeComponent();

        SvCanvas.Width = SvWidth;
        SvCanvas.Height = SvHeight;
        HueCanvas.Width = HueWidth;
        HueCanvas.Height = SvHeight;

        BuildGradients();

        (_hue, _saturation, _value) = ColorMath.RgbToHsv(initial);
        SyncFromHsv();
    }

    /// <summary>用户选定的颜色（对话框关闭后读）。</summary>
    public ThemeColor SelectedColor { get; private set; }

    /// <summary>色域：色相底 → 白→透明 → 透明→黑 三层叠加（经典 SV 面板画法）。</summary>
    private void BuildGradients()
    {
        Place(SvHue, 0, 0, SvWidth, SvHeight);
        Place(SvWhite, 0, 0, SvWidth, SvHeight);
        Place(SvBlack, 0, 0, SvWidth, SvHeight);

        // 白 → 透明（横向：x=0 全白 = 饱和度 0）。
        SvWhite.Fill = new LinearGradientBrush(
            Colors.White, Colors.Transparent, new Point(0, 0.5), new Point(1, 0.5));

        // 透明 → 黑（纵向：y=底部全黑 = 明度 0）。
        SvBlack.Fill = new LinearGradientBrush(
            Colors.Transparent, Colors.Black, new Point(0.5, 0), new Point(0.5, 1));

        // 色相条：6 段虹色。
        var hueBrush = new LinearGradientBrush
        {
            StartPoint = new Point(0.5, 0),
            EndPoint = new Point(0.5, 1),
        };
        for (var i = 0; i <= 6; i++)
        {
            hueBrush.GradientStops.Add(new GradientStop(
                Color.FromRgb(
                    ColorMath.HsvToRgb(i * 60, 1, 1).R,
                    ColorMath.HsvToRgb(i * 60, 1, 1).G,
                    ColorMath.HsvToRgb(i * 60, 1, 1).B),
                i / 6.0));
        }

        Place(HueBar, 0, 0, HueWidth, SvHeight);
        HueBar.Fill = hueBrush;

        // 标记点：细描边圆（描边颜色随底色明暗反转，任何位置都看得见）。
        SvMarker.Width = MarkerSize;
        SvMarker.Height = MarkerSize;
        SvMarker.StrokeThickness = 2;
        HueMarker.Width = HueWidth + 8;
        HueMarker.Height = 4;
        HueMarker.RadiusX = 2;
        HueMarker.RadiusY = 2;
    }

    private static void Place(Shape shape, double x, double y, double w, double h)
    {
        shape.Width = w;
        shape.Height = h;
        System.Windows.Controls.Canvas.SetLeft(shape, x);
        System.Windows.Controls.Canvas.SetTop(shape, y);
    }

    /// <summary>HSV → 三个 UI 同步（色相底 / 标记位置 / 颜色值输入框 / 预览块）。</summary>
    private void SyncFromHsv()
    {
        _syncing = true;
        try
        {
            var hueColor = ColorMath.HsvToRgb(_hue, 1, 1);
            SvHue.Fill = new SolidColorBrush(Color.FromRgb(hueColor.R, hueColor.G, hueColor.B));

            var current = ColorMath.HsvToRgb(_hue, _saturation, _value);
            var currentWpf = Color.FromRgb(current.R, current.G, current.B);

            // 标记点反色描边（黑底用白描边、白底用黑描边）。
            var luminance = (0.299 * current.R) + (0.587 * current.G) + (0.114 * current.B);
            SvMarker.Stroke = new SolidColorBrush(luminance > 128 ? Colors.Black : Colors.White);
            SvMarker.Fill = new SolidColorBrush(currentWpf);

            System.Windows.Controls.Canvas.SetLeft(SvMarker, (_saturation * SvWidth) - (MarkerSize / 2));
            System.Windows.Controls.Canvas.SetTop(SvMarker, ((1 - _value) * SvHeight) - (MarkerSize / 2));

            HueMarker.Fill = new SolidColorBrush(currentWpf);
            System.Windows.Controls.Canvas.SetTop(HueMarker, (_hue / 360 * SvHeight) - 2);

            PreviewSwatch.Background = new SolidColorBrush(currentWpf);
            HexBox.Text = $"#{current.R:X2}{current.G:X2}{current.B:X2}";
            SelectedColor = current;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void OnSvPointer(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        ApplySv(e.GetPosition(SvCanvas));
    }

    private void OnSvMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        ApplySv(e.GetPosition(SvCanvas));
    }

    private void ApplySv(Point p)
    {
        _saturation = Math.Clamp(p.X / SvWidth, 0, 1);
        _value = Math.Clamp(1 - (p.Y / SvHeight), 0, 1);
        SyncFromHsv();
    }

    private void OnHuePointer(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        ApplyHue(e.GetPosition(HueCanvas));
    }

    private void OnHueMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed)
        {
            return;
        }

        ApplyHue(e.GetPosition(HueCanvas));
    }

    private void ApplyHue(Point p)
    {
        _hue = Math.Clamp(p.Y / SvHeight, 0, 1) * 360;
        SyncFromHsv();
    }

    private void OnHexKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            CommitHex();
        }
    }

    private void OnHexCommit(object sender, KeyboardFocusChangedEventArgs e) => CommitHex();

    private void CommitHex()
    {
        if (_syncing)
        {
            return;
        }

        if (!ThemeColor.TryParse(HexBox.Text.Trim(), out var color))
        {
            PickerHint.Text = "颜色值认不出来，形如井号开头的 6 位十六进制。";
            return;
        }

        PickerHint.Text = string.Empty;
        (_hue, _saturation, _value) = ColorMath.RgbToHsv(color);
        SyncFromHsv();
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        CommitHex();
        DialogResult = true;
    }
}
