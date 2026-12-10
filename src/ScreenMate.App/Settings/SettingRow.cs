using System.Windows;
using System.Windows.Controls;
using System.Windows.Markup;

namespace ScreenMate.App.Settings;

/// <summary>
/// 设置行（官方 SettingsCard 的行形态：标题 + 说明在左，控件在右）。
///
/// <para><b>为什么要有这个基元</b>：以前 11 个页面各自拼 Grid，标签列宽有 140 / 100 / 56 / 44 / 76 四种，
/// 控件宽度策略三种（拉满 / 固定 / 220）→ 同一套设置页看起来像五个软件（docs/design/39 B1 / C1）。</para>
///
/// <para><b>用法</b>（XAML）：<c>&lt;settings:SettingRow Header="接管副屏" Description="…"&gt;&lt;ComboBox …/&gt;&lt;/settings:SettingRow&gt;</c>；
/// 代码里 <c>new SettingRow { Header = …, RowContent = … }</c>。</para>
/// <para>这里只有依赖属性，没有任何逻辑 —— App 层无自动化测试，逻辑一律下沉 Core。</para>
/// </summary>
[ContentProperty(nameof(RowContent))]
public class SettingRow : Control
{
    /// <summary>标题（必填）。</summary>
    public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
        nameof(Header),
        typeof(string),
        typeof(SettingRow),
        new PropertyMetadata(string.Empty));

    /// <summary>说明（可选；为空时不占行高）。</summary>
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description),
        typeof(string),
        typeof(SettingRow),
        new PropertyMetadata(null));

    /// <summary>右侧的控件（按钮 / 下拉 / 输入框 / 开关…）。</summary>
    public static readonly DependencyProperty RowContentProperty = DependencyProperty.Register(
        nameof(RowContent),
        typeof(object),
        typeof(SettingRow),
        new PropertyMetadata(null));

    /// <summary>左侧的前置内容（插件徽标 / 图标；可选，为空时不占列宽）。</summary>
    public static readonly DependencyProperty LeadingContentProperty = DependencyProperty.Register(
        nameof(LeadingContent),
        typeof(object),
        typeof(SettingRow),
        new PropertyMetadata(null));

    /// <summary>标题右侧的弱信息（id · 版本这类 meta；可选，为空时不占位）。</summary>
    public static readonly DependencyProperty MetaProperty = DependencyProperty.Register(
        nameof(Meta),
        typeof(string),
        typeof(SettingRow),
        new PropertyMetadata(null));

    public SettingRow()
    {
        // 样式在 Themes/Controls.xaml（SettingRowStyle）。不用 DefaultStyleKey：
        // WPF 的默认样式只查主题的 generic.xaml，不查 Application.Resources，
        // 用 SetResourceReference 才能既拿到样式、又跟着主题刷新。
        SetResourceReference(StyleProperty, "SettingRowStyle");
        Focusable = false;
        IsTabStop = false;
    }

    /// <summary>标题。</summary>
    public string Header
    {
        get => (string)GetValue(HeaderProperty);
        set => SetValue(HeaderProperty, value);
    }

    /// <summary>说明（可选）。</summary>
    public string? Description
    {
        get => (string?)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    /// <summary>右侧控件。</summary>
    public object? RowContent
    {
        get => GetValue(RowContentProperty);
        set => SetValue(RowContentProperty, value);
    }

    /// <summary>左侧前置内容（插件徽标 / 图标）。</summary>
    public object? LeadingContent
    {
        get => GetValue(LeadingContentProperty);
        set => SetValue(LeadingContentProperty, value);
    }

    /// <summary>标题右侧的弱信息。</summary>
    public string? Meta
    {
        get => (string?)GetValue(MetaProperty);
        set => SetValue(MetaProperty, value);
    }
}
