using System.Windows.Controls;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Themes;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>
/// 「外观」页：深浅色（跟随系统 / 强制）与当前强调色（docs/design/38）。
///
/// <para>这一页只做两件事：把用户的选择写回设置、把系统当前状态显示出来。
/// **主题切换的生效逻辑不在这里**（在 <c>App/Themes/ThemeService.cs</c>），
/// 设置窗口点「保存」后由组合根调用 <c>SetMode</c>。</para>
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
    }

    /// <inheritdoc />
    public string Title => "外观";

    /// <inheritdoc />
    public string? Description => "设置窗口的深浅色与强调色（跟随系统）。";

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
            BlurBox.IsChecked = settings.DashboardBlur;
            FluentMenuBox.IsChecked = settings.UseFluentTrayMenu;
        }
        finally
        {
            _suppressSelection = false;
        }

        RefreshHints();
    }

    /// <inheritdoc />
    public void Capture(AppSettings settings)
    {
        if (ThemeBox.SelectedItem is ThemeChoice choice)
        {
            settings.AppTheme = choice.Mode;
        }

        settings.DashboardBlur = BlurBox.IsChecked == true;
        settings.UseFluentTrayMenu = FluentMenuBox.IsChecked == true;
    }

    /// <inheritdoc />
    public void OnShown()
    {
        // 系统主题可能在我们打开设置的这段时间里变过 → 重新读一次。
        _context.Theme?.Refresh();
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

    private void RefreshHints()
    {
        var theme = _context.Theme;
        var systemLight = ThemeSystemProbe.IsSystemLight();

        ThemeHint.Text = theme is null
            ? "当前：跟随系统。"
            : $"当前：{(theme.Variant == ThemeVariant.Light ? "浅色" : "深色")}（系统是{(systemLight ? "浅色" : "深色")}）。修改后点「保存」生效。";

        if (theme is null)
        {
            AccentHint.Text = "强调色取自系统设置。";
            return;
        }

        var accent = theme.Accent.Base.ToHexRgb();
        AccentHint.Text = theme.IsHighContrast
            ? "系统开启了高对比度：界面颜色跟随系统配色（不再使用内置强调色）。"
            : $"当前强调色 {accent}（跟随系统「个性化 → 颜色」）。";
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
}
