using System.Windows;
using System.Windows.Controls;
using ScreenMate.Plugins;

namespace ScreenMate.App.Settings;

/// <summary>
/// 插件标识块（图标 + 底板）—— 宿主 chrome 里**唯一**的插件图标渲染方式。
///
/// <para>规则（docs/design/40 §4）：宿主 chrome 一律用 Segoe Fluent Icons 的单色字形
/// （manifest 的 <c>iconGlyph</c>）；只有老插件没有字形时才回退到 emoji / 名字首字。
/// 尺寸与圆角一律走 token，这里不写任何数值。</para>
/// </summary>
internal static class PluginBadge
{
    /// <summary>
    /// 造一个插件标识块。
    /// </summary>
    /// <param name="plugin">插件描述。</param>
    /// <param name="tileSizeKey">底板边长的资源键（如 <c>Space48Value</c>）。</param>
    /// <param name="glyphSizeKey">图标字号的资源键（如 <c>IconSizeXLargeValue</c>）。</param>
    /// <returns>可直接放进 Grid 的 Border。</returns>
    public static Border Create(PluginDescriptor plugin, string tileSizeKey, string glyphSizeKey)
    {
        var border = new Border { VerticalAlignment = VerticalAlignment.Center };
        border.SetResourceReference(FrameworkElement.WidthProperty, tileSizeKey);
        border.SetResourceReference(FrameworkElement.HeightProperty, tileSizeKey);
        border.SetResourceReference(Border.CornerRadiusProperty, "RadiusXLargeCorner");
        border.SetResourceReference(Border.BackgroundProperty, "SubtleSelectedBrush");

        var text = new TextBlock
        {
            Text = plugin.HasGlyph ? plugin.IconGlyph : plugin.Badge,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        text.SetResourceReference(TextBlock.FontSizeProperty, glyphSizeKey);

        if (plugin.HasGlyph)
        {
            text.SetResourceReference(TextBlock.FontFamilyProperty, "FontFamilyIcon");
            text.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        }

        border.Child = text;
        return border;
    }
}
