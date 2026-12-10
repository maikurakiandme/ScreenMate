using System.Windows;
using System.Windows.Media;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Themes;

/// <summary>
/// 高对比度的接线层：WPF 侧的颜色字典是生成产物 <c>Themes/Tokens.HighContrast.xaml</c>
/// （每个 token 引用一个 <see cref="SystemColors" /> 资源键，见 <see cref="ThemeArtifactWriter.HighContrastXaml" />），
/// 这里只提供「读当前系统色」的能力 —— 托盘图标不是 WPF 资源，用不了那份字典。
/// </summary>
internal static class HighContrastResources
{
    /// <summary>角色 → 当前系统色（读快照）。</summary>
    /// <param name="role">系统色角色。</param>
    /// <returns>当前颜色。</returns>
    public static Color CurrentColor(HighContrastRole role) => role switch
    {
        HighContrastRole.Window => SystemColors.WindowColor,
        HighContrastRole.WindowText => SystemColors.WindowTextColor,
        HighContrastRole.Control => SystemColors.ControlColor,
        HighContrastRole.Highlight => SystemColors.HighlightColor,
        HighContrastRole.HighlightText => SystemColors.HighlightTextColor,
        HighContrastRole.GrayText => SystemColors.GrayTextColor,
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "未登记的系统色角色"),
    };
}
