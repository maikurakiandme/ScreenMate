using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace ScreenMate.App.Settings;

/// <summary>
/// 技术细节折叠区（组件清单里的一项，见 docs/design/40 §七）。
///
/// <para><b>为什么要它</b>：设置页里有些说明天生很长（光标接缝策略、虚拟缝、MPO、DPAPI…）。
/// 直接摊在页面上 → 整页都是字 → 用户找不到真正要改的那一项。
/// 现在页面主体只留「这个设置是干什么的」一句话，复杂的解释收进这里，默认收起。</para>
///
/// <para>用法（XAML）：<c>&lt;settings:DetailsExpander Header="技术细节"&gt;…&lt;/settings:DetailsExpander&gt;</c>；
/// 代码里 <c>new DetailsExpander { Header = "技术细节" }</c>。</para>
/// <para>这里只有依赖属性，没有任何逻辑 —— App 层无自动化测试，逻辑一律下沉 Core。</para>
/// </summary>
public class DetailsExpander : ContentControl
{
    /// <summary>标题行文字（必填）。</summary>
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header),
        typeof(string),
        typeof(DetailsExpander),
        new PropertyMetadata(string.Empty));

    /// <summary>是否展开（默认收起）。</summary>
    public static readonly DependencyProperty IsExpandedProperty = DependencyProperty.Register(
        nameof(IsExpanded),
        typeof(bool),
        typeof(DetailsExpander),
        new PropertyMetadata(false));

    public DetailsExpander()
    {
        // 样式在 Themes/Controls.xaml（DetailsExpanderStyle）。不用 DefaultStyleKey：
        // WPF 的默认样式只查主题的 generic.xaml，查不到 Application.Resources 里的样式。
        SetResourceReference(StyleProperty, "DetailsExpanderStyle");
        Focusable = false;
        IsTabStop = false;
    }

    /// <summary>标题行文字。</summary>
    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>是否展开。</summary>
    public bool IsExpanded
    {
        get => (bool)GetValue(IsExpandedProperty);
        set => SetValue(IsExpandedProperty, value);
    }
}
