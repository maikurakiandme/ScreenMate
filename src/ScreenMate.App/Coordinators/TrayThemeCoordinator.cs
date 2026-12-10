using ScreenMate.App.Themes;
using ScreenMate.App.Tray;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 托盘图标跟随主题的接线层（组合根只做装配，不写判定）。
///
/// <para>规则（docs/design/40 §4.3）：两态**同形**，只靠颜色区分 ——
/// 空闲 = 中性文本色（跟随任务栏深浅），接管 = 系统强调色（取已保证可读的那一档）。</para>
/// </summary>
public sealed class TrayThemeCoordinator : IDisposable
{
    private readonly ThemeService _theme;
    private readonly Func<TrayIconController?> _tray;

    /// <param name="theme">主题服务（深浅色与强调色的唯一来源）。</param>
    /// <param name="tray">托盘控制器（启动早期可能还没有 → 用委托惰性取）。</param>
    public TrayThemeCoordinator(ThemeService theme, Func<TrayIconController?> tray)
    {
        _theme = theme;
        _tray = tray;
        _theme.Changed += OnThemeChanged;
        Apply();
    }

    /// <summary>按当前主题重画托盘图标。</summary>
    public void Apply()
    {
        var tray = _tray();
        if (tray is null)
        {
            return;
        }

        if (_theme.IsHighContrast)
        {
            // 高对比度：图标颜色也跟随系统色（空闲 = 窗口文字色，接管 = 系统选中色）。
            tray.ApplyThemeIcons(SystemColor(HighContrastRole.WindowText), SystemColor(HighContrastRole.Highlight));
            return;
        }

        var idle = ThemeTokens.ColorOf("TextSecondary", _theme.Variant)!.Value;
        tray.ApplyThemeIcons(idle, _theme.Accent.Foreground);
    }

    /// <summary>系统色 → Core 的颜色值（托盘渲染器不认 WPF 的 Color）。</summary>
    /// <param name="role">系统色角色。</param>
    /// <returns>颜色。</returns>
    private static ThemeColor SystemColor(HighContrastRole role)
    {
        var color = HighContrastResources.CurrentColor(role);
        return new ThemeColor(color.R, color.G, color.B, color.A);
    }

    /// <inheritdoc />
    public void Dispose() => _theme.Changed -= OnThemeChanged;

    private void OnThemeChanged(object? sender, EventArgs e) => Apply();
}
