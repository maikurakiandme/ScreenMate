using System.Windows;
using System.Windows.Controls;
using ScreenMate.Plugins;

namespace ScreenMate.App.Settings;

/// <summary>
/// 插件页头（徽标 + 名称 + id / 版本元信息）—— 组件清单里的一项（docs/design/40 §七）。
///
/// <para><b>为什么要抽成组件</b>：以前这个页头是在页面 code-behind 里手拼 Grid 拼出来的，
/// 违反了「页面不许手拼 Grid」的硬线；抽出来之后页面只留一行胶水，尺寸与颜色全部走 token。</para>
/// </summary>
internal static class PluginHeader
{
    /// <summary>造一个插件页头。</summary>
    /// <param name="plugin">插件描述。</param>
    /// <returns>可直接放进卡片的元素。</returns>
    public static UIElement Create(PluginDescriptor plugin)
    {
        var root = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        root.Children.Add(PluginBadge.Create(plugin, "Space48Value", "IconSizeXLargeValue"));

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        info.SetResourceReference(FrameworkElement.MarginProperty, "SettingRowLeadingMarginThickness");

        var title = new TextBlock { Text = plugin.Name, FontWeight = FontWeights.SemiBold };
        title.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeSubtitleValue");
        title.SetResourceReference(TextBlock.LineHeightProperty, "LineHeightSubtitleValue");
        info.Children.Add(title);

        var metaText = $"{plugin.Id} · v{plugin.Version}{(plugin.IsBuiltIn ? " · 内置" : " · 用户安装")}";
        if (!string.IsNullOrWhiteSpace(plugin.Author))
        {
            metaText += $" · {plugin.Author}";
        }

        var meta = new TextBlock { Text = metaText };
        meta.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeCaptionValue");
        meta.SetResourceReference(TextBlock.LineHeightProperty, "LineHeightCaptionValue");
        meta.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        meta.SetResourceReference(FrameworkElement.MarginProperty, "DescriptionMarginThickness");
        info.Children.Add(meta);

        root.Children.Add(info);
        return root;
    }
}
