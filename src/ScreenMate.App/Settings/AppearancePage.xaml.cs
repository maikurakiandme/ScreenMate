using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Themes;
using UserControl = System.Windows.Controls.UserControl;

// System.Windows 里也有一个 ThemeMode（WPF 的主题枚举），这里明确用我们自己的。
using ThemeMode = ScreenMate.Core.Themes.ThemeMode;

namespace ScreenMate.App.Settings;

/// <summary>
/// 「外观」页：深浅色（跟随系统 / 强制）、强调色（跟随系统 / 色块 / 自定义）与托盘、仪表盘开关。
///
/// <para>这一页只做两件事：把用户的选择写回设置、把当前状态显示出来。
/// **主题切换的生效逻辑不在这里**（在 <c>App/Themes/ThemeService.cs</c>），
/// 设置窗口点「保存」后由组合根调用 <c>SetMode</c> / <c>SetAccent</c>。</para>
///
/// <para>强调色（2026-12-12 用户要求）：原来只有一句「跟着系统」的说明文字 —— 显示信息却不能选。
/// 现在是「跟随系统 / 自定义」，自定义 = 预设色块（<see cref="ThemeAccentPresets" />）或任意颜色值。</para>
/// </summary>
public partial class AppearancePage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;
    private bool _suppressSelection;

    public AppearancePage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        ThemeBox.Items.Add(new ThemeChoice("跟随系统", ThemeMode.Auto));
        ThemeBox.Items.Add(new ThemeChoice("浅色", ThemeMode.Light));
        ThemeBox.Items.Add(new ThemeChoice("深色", ThemeMode.Dark));

        AccentModeBox.Items.Add(new AccentChoice("跟随系统", AccentMode.System));
        AccentModeBox.Items.Add(new AccentChoice("自定义", AccentMode.Custom));

        PerformanceBox.Items.Add(new PerformanceChoice("性能优先", PerformanceTiers.Performance));
        PerformanceBox.Items.Add(new PerformanceChoice("平衡", PerformanceTiers.Balanced));
        PerformanceBox.Items.Add(new PerformanceChoice("省电", PerformanceTiers.Saver));

        foreach (var preset in ThemeAccentPresets.All)
        {
            AccentSwatchList.Items.Add(new SwatchItem(
                preset.Name,
                preset.Color.ToHexRgb(),
                new SolidColorBrush(Color.FromRgb(preset.Color.R, preset.Color.G, preset.Color.B))));
        }
    }

    /// <inheritdoc />
    public string Title => "外观";

    /// <inheritdoc />
    public string? Description => "深浅色、强调色、托盘菜单与副屏卡片外观。";

    /// <inheritdoc />
    public void Load(AppSettings settings)
    {
        _suppressSelection = true;
        try
        {
            var mode = settings.AppTheme;
            var index = 0;
            for (var i = 0; i < ThemeBox.Items.Count; i++)
            {
                if (ThemeBox.Items[i] is ThemeChoice choice && choice.Mode == mode)
                {
                    index = i;
                    break;
                }
            }

            ThemeBox.SelectedIndex = index;

            AccentModeBox.SelectedIndex = settings.AccentMode == AccentMode.Custom ? 1 : 0;
            AccentHexBox.Text = settings.AccentColor;
            SelectSwatchMatching(settings.AccentColor);

            var card = CardAppearance.Resolve(settings);
            CardOpacitySlider.Value = card.OpacityPercent;
            CardBlurSlider.Value = card.BlurPx;
            CardBorderBox.IsChecked = card.Border;
            CardSmartColorBox.IsChecked = card.SmartColor;
            FluentMenuBox.IsChecked = settings.UseFluentTrayMenu;

            var tier = PerformanceTiers.Normalize(settings.PerformanceTier);
            var tierIndex = 0;
            for (var i = 0; i < PerformanceBox.Items.Count; i++)
            {
                if (PerformanceBox.Items[i] is PerformanceChoice choice && choice.Tier == tier)
                {
                    tierIndex = i;
                    break;
                }
            }

            PerformanceBox.SelectedIndex = tierIndex;
        }
        finally
        {
            _suppressSelection = false;
        }

        UpdateAccentControlsEnabled();
        UpdateCardLabels();
        RefreshHints();
    }

    /// <inheritdoc />
    public void Capture(AppSettings settings)
    {
        if (ThemeBox.SelectedItem is ThemeChoice choice)
        {
            settings.AppTheme = choice.Mode;
        }

        settings.AccentMode = AccentModeBox.SelectedItem is AccentChoice accentChoice
            ? accentChoice.Mode
            : AccentMode.System;
        settings.AccentColor = AccentHexBox.Text.Trim();

        var opacity = CardAppearance.NormalizeOpacity((int)Math.Round(CardOpacitySlider.Value));
        var blur = CardAppearance.NormalizeBlur((int)Math.Round(CardBlurSlider.Value));
        settings.DashboardCardOpacity = opacity;
        settings.DashboardCardBlur = blur;
        settings.DashboardCardBorder = CardBorderBox.IsChecked == true;
        settings.DashboardCardSmartColor = CardSmartColorBox.IsChecked == true;
        // 旧字段同步写一份，回退或旧版读取时不丢含义。
        settings.DashboardBlur = blur > 0;
        settings.UseFluentTrayMenu = FluentMenuBox.IsChecked == true;
        settings.PerformanceTier = PerformanceBox.SelectedItem is PerformanceChoice performanceChoice
            ? performanceChoice.Tier
            : PerformanceTiers.Balanced;
    }

    /// <inheritdoc />
    public void OnShown()
    {
        // 系统主题可能在我们打开设置的这段时间里变过 → 重新读一次。
        _context.Theme?.Refresh();
        RefreshHints();
    }

    private void OnCardOpacityChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSelection)
        {
            return;
        }

        // 只刷新数值显示；真正生效在点「保存」之后（草稿机制，docs/design/31）。
        UpdateCardLabels();
    }

    private void OnCardBlurChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (_suppressSelection)
        {
            return;
        }

        UpdateCardLabels();
    }

    /// <summary>把卡片外观四项拨回默认值（只改草稿，点「保存」后生效）。</summary>
    private void OnResetCardAppearance(object sender, RoutedEventArgs e)
    {
        var defaults = CardAppearance.Defaults;
        _suppressSelection = true;
        try
        {
            CardOpacitySlider.Value = defaults.OpacityPercent;
            CardBlurSlider.Value = defaults.BlurPx;
            CardBorderBox.IsChecked = defaults.Border;
            CardSmartColorBox.IsChecked = defaults.SmartColor;
        }
        finally
        {
            _suppressSelection = false;
        }

        UpdateCardLabels();
        RefreshHints();
    }

    /// <summary>滑块右侧的数值文本（控件构造完成前的事件直接忽略）。</summary>
    private void UpdateCardLabels()
    {
        if (CardOpacityValue is null || CardBlurValue is null)
        {
            return;
        }

        CardOpacityValue.Text = $"{Math.Round(CardOpacitySlider.Value):0}%";
        var blur = Math.Round(CardBlurSlider.Value);
        CardBlurValue.Text = blur <= 0 ? "关闭" : $"{blur:0}px";
    }

    private void OnPerformanceChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        // 只刷新提示；真正生效在点「保存」之后（草稿机制，docs/design/31）。
        RefreshHints();
    }

    private void OnThemeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        // 只更新提示文字；真正的切换在点「保存」之后（草稿机制，见 docs/design/31）。
        RefreshHints();
    }

    private void OnAccentModeChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        UpdateAccentControlsEnabled();
        RefreshHints();
    }

    private void OnAccentSwatchChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressSelection || AccentSwatchList.SelectedItem is not SwatchItem swatch)
        {
            return;
        }

        // 点色块 = 填入它的颜色值（自定义输入框是唯一真源，色块只是快捷入口）。
        AccentHexBox.Text = swatch.Hex;
        RefreshHints();
    }

    private void OnAccentHexChanged(object sender, TextChangedEventArgs e)
    {
        if (_suppressSelection)
        {
            return;
        }

        // 手输的颜色与色块对得上就同步选中态，对不上就取消选中。
        SelectSwatchMatching(AccentHexBox.Text);
        RefreshHints();
    }

    private void OnPickAccentColor(object sender, RoutedEventArgs e)
    {
        // Fluent 选色器（2026-12-12）：系统 ColorDialog 是 Win32 视觉，与设计系统不搭。
        var initial = ThemeColor.TryParse(AccentHexBox.Text.Trim(), out var current)
            ? current
            : ThemeColor.White;

        var dialog = new ColorPickerDialog(initial)
        {
            Owner = Window.GetWindow(this),
        };

        if (dialog.ShowDialog() == true)
        {
            _suppressSelection = true;
            AccentHexBox.Text = dialog.SelectedColor.ToHexRgb();
            _suppressSelection = false;
            SelectSwatchMatching(AccentHexBox.Text);
            RefreshHints();
        }
    }

    /// <summary>自定义模式才启用色块与颜色输入（跟随系统时淡显，不误导可点）。</summary>
    private void UpdateAccentControlsEnabled()
    {
        var custom = AccentModeBox.SelectedItem is AccentChoice { Mode: AccentMode.Custom };
        AccentSwatchList.IsEnabled = custom;
        AccentSwatchList.Opacity = custom ? 1 : 0.5;
        AccentHexBox.IsEnabled = custom;
    }

    /// <summary>颜色值正好是某个预设色块时选中它（手输与色块共用一个真源）。</summary>
    private void SelectSwatchMatching(string? hex)
    {
        var wanted = (hex ?? string.Empty).Trim();
        var wasSuppressed = _suppressSelection;
        _suppressSelection = true;
        try
        {
            AccentSwatchList.SelectedItem = AccentSwatchList.Items
                .OfType<SwatchItem>()
                .FirstOrDefault(s => string.Equals(s.Hex, wanted, StringComparison.OrdinalIgnoreCase));
        }
        finally
        {
            // 恢复原值（Load 期间调进来时，外面还罩着一层抑制）。
            _suppressSelection = wasSuppressed;
        }
    }

    private void RefreshHints()
    {
        PerformanceHint.Text = PerformanceBox.SelectedItem is PerformanceChoice { Tier: PerformanceTiers.Saver }
            ? "当前：省电。动画与光效暂停，卡片不再模糊背景。"
            : "改动后点「保存」生效：动画卡片数与光效按档位重新分配。";
        var theme = _context.Theme;
        var systemLight = ThemeSystemProbe.IsSystemLight();

        ThemeHint.Text = theme is null
            ? "当前：跟随系统。"
            : $"当前：{(theme.Variant == ThemeVariant.Light ? "浅色" : "深色")}"
              + $"（系统是{(systemLight ? "浅色" : "深色")}）。改动后点「保存」生效。";

        if (theme is null)
        {
            AccentHint.Text = "当前强调色取自系统设置。";
            return;
        }

        if (theme.IsHighContrast)
        {
            AccentHint.Text = "系统开着高对比度，界面颜色跟着系统配色走。";
            return;
        }

        var custom = AccentModeBox.SelectedItem is AccentChoice { Mode: AccentMode.Custom };
        var hex = AccentHexBox.Text.Trim();
        var current = theme.Accent.Base.ToHexRgb();

        if (!custom)
        {
            AccentHint.Text = $"当前强调色 {current}（跟随系统）。改动后点「保存」生效。";
            return;
        }

        if (AccentModes.ResolveCustom(hex) is null)
        {
            AccentHint.Text = "颜色值没认出来（要用 #RRGGBB 这种写法）；保存后会退回跟随系统。";
            return;
        }

        AccentHint.Text = $"自定义强调色 {hex}（当前生效 {current}）。改动后点「保存」生效。";
    }

    /// <summary>下拉项：显示名 + 枚举值。</summary>
    private sealed class ThemeChoice
    {
        public ThemeChoice(string label, ThemeMode mode)
        {
            Label = label;
            Mode = mode;
        }

        public string Label { get; }

        public ThemeMode Mode { get; }

        /// <inheritdoc />
        public override string ToString() => Label;
    }

    /// <summary>强调色模式下拉项。</summary>
    private sealed class AccentChoice
    {
        public AccentChoice(string label, AccentMode mode)
        {
            Label = label;
            Mode = mode;
        }

        public string Label { get; }

        public AccentMode Mode { get; }

        /// <inheritdoc />
        public override string ToString() => Label;
    }

    /// <summary>性能档位下拉项。</summary>
    private sealed class PerformanceChoice
    {
        public PerformanceChoice(string label, string tier)
        {
            Label = label;
            Tier = tier;
        }

        public string Label { get; }

        public string Tier { get; }

        /// <inheritdoc />
        public override string ToString() => Label;
    }

    /// <summary>色块项（显示名 + 颜色值 + 画刷）。</summary>
    private sealed class SwatchItem
    {
        public SwatchItem(string name, string hex, Brush brush)
        {
            Name = name;
            Hex = hex;
            Brush = brush;
        }

        public string Name { get; }

        public string Hex { get; }

        public Brush Brush { get; }
    }
}
