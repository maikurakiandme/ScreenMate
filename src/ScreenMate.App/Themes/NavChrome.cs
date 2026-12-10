using System.Windows;

namespace ScreenMate.App.Themes;

/// <summary>
/// 导航项的附加属性（图标字形）。
///
/// <para><b>为什么不用 Header 装图标</b>：设置窗口的导航项 <c>Header</c> 必须是**字符串**——
/// 界面冒烟脚本（<c>tools/smoke/*.ps1</c>）靠 UIA 的 TreeItem 可访问名定位菜单项，
/// Header 一旦变成 StackPanel，可访问名就可能变成空或拼接串 → 冒烟全红。</para>
///
/// <para>字形取自 Segoe Fluent Icons（Win11），Win10 回退 Segoe MDL2 Assets；
/// 用到的码位都渲染验证过（2026-12）。</para>
/// </summary>
public static class NavChrome
{
    /// <summary>图标字形（Segoe Fluent Icons 码位，如 <c>E80F</c>）；为空时保留图标列占位。</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.RegisterAttached(
        "Glyph",
        typeof(string),
        typeof(NavChrome),
        new PropertyMetadata(null));

    /// <summary>设置图标字形。</summary>
    public static void SetGlyph(DependencyObject element, string? value)
        => element.SetValue(GlyphProperty, value);

    /// <summary>读取图标字形。</summary>
    public static string? GetGlyph(DependencyObject element)
        => (string?)element.GetValue(GlyphProperty);
}
