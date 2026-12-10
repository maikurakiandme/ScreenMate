using System.Windows;
using System.Windows.Controls;

namespace ScreenMate.App.Settings;

/// <summary>
/// 空状态（图标 + 标题 + 说明 + 可选动作）—— 组件清单里的一项（docs/design/40 §七）。
///
/// <para><b>为什么要有它</b>：场景 / 定时 / 插件列表为空时，以前只在卡片里放一句话，
/// 既不知道「这是什么」、也不知道「下一步做什么」。空状态是列表类界面的标准形态。</para>
///
/// <para>形状与颜色全部走 token；图标必须是**已渲染验证**的 Segoe Fluent Icons 码位。</para>
/// </summary>
internal static class EmptyState
{
    /// <summary>造一个空状态。</summary>
    /// <param name="glyph">图标码位（已验证，如 <c>E8F1</c>）。</param>
    /// <param name="title">标题（一句话说清「这里是什么」）。</param>
    /// <param name="description">说明（下一步怎么做；可空）。</param>
    /// <param name="action">动作按钮（可空）。</param>
    /// <returns>可直接放进卡片 / 容器的元素。</returns>
    public static UIElement Create(string glyph, string title, string? description = null, UIElement? action = null)
    {
        var root = new StackPanel
        {
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
        };
        root.SetResourceReference(FrameworkElement.MarginProperty, "EmptyStateMarginThickness");

        var icon = new TextBlock { Text = glyph, HorizontalAlignment = HorizontalAlignment.Center };
        icon.SetResourceReference(TextBlock.FontFamilyProperty, "FontFamilyIcon");
        icon.SetResourceReference(TextBlock.FontSizeProperty, "IconSizeXLargeValue");
        icon.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        root.Children.Add(icon);

        var titleBlock = new TextBlock
        {
            Text = title,
            HorizontalAlignment = HorizontalAlignment.Center,
            FontWeight = FontWeights.SemiBold,
        };
        titleBlock.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeBodyValue");
        titleBlock.SetResourceReference(TextBlock.LineHeightProperty, "LineHeightBodyValue");
        titleBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextPrimaryBrush");
        titleBlock.SetResourceReference(FrameworkElement.MarginProperty, "EmptyStateTitleMarginThickness");
        root.Children.Add(titleBlock);

        if (!string.IsNullOrWhiteSpace(description))
        {
            var descriptionBlock = new TextBlock
            {
                Text = description,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
            };
            descriptionBlock.SetResourceReference(TextBlock.FontSizeProperty, "FontSizeCaptionValue");
            descriptionBlock.SetResourceReference(TextBlock.LineHeightProperty, "LineHeightCaptionValue");
            descriptionBlock.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            descriptionBlock.SetResourceReference(FrameworkElement.MarginProperty, "EmptyStateDescriptionMarginThickness");
            root.Children.Add(descriptionBlock);
        }

        if (action is not null)
        {
            if (action is FrameworkElement element)
            {
                element.SetResourceReference(FrameworkElement.MarginProperty, "ButtonRowMarginThickness");
                element.HorizontalAlignment = HorizontalAlignment.Center;
            }

            root.Children.Add(action);
        }

        return root;
    }
}
