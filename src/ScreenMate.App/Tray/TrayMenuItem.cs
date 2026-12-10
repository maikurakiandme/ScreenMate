using System.Windows;
using System.Windows.Controls;

namespace ScreenMate.App.Tray;

/// <summary>
/// Fluent 托盘菜单的一行（图标 / 勾选 + 文本 + 子菜单箭头）。
///
/// <para>只有依赖属性与两个事件，形状与颜色全在 <c>Themes/TrayMenu.xaml</c> 的
/// <c>TrayMenuItemStyle</c> 里（走 token）；菜单的键盘导航、定位、子菜单由
/// <see cref="FluentTrayMenu" /> 负责。</para>
/// </summary>
public class TrayMenuItem : Control
{
    /// <summary>文本。</summary>
    public static readonly DependencyProperty TextProperty = DependencyProperty.Register(
        nameof(Text), typeof(string), typeof(TrayMenuItem), new PropertyMetadata(string.Empty));

    /// <summary>图标字形（Segoe Fluent Icons 码位；可空）。</summary>
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
        nameof(Glyph), typeof(string), typeof(TrayMenuItem), new PropertyMetadata(null));

    /// <summary>勾选态（勾选时图标位换成对勾；CheckboxStyle 项则换成打勾框）。</summary>
    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.Register(
        nameof(IsChecked), typeof(bool), typeof(TrayMenuItem), new PropertyMetadata(false));

    /// <summary>复选框样式（勾选指示画成空框 / 打勾框，不叠对勾、不换图标）。</summary>
    public static readonly DependencyProperty CheckboxStyleProperty = DependencyProperty.Register(
        nameof(CheckboxStyle), typeof(bool), typeof(TrayMenuItem), new PropertyMetadata(false));

    /// <summary>是不是子菜单（右侧显示箭头）。</summary>
    public static readonly DependencyProperty HasSubmenuProperty = DependencyProperty.Register(
        nameof(HasSubmenu), typeof(bool), typeof(TrayMenuItem), new PropertyMetadata(false));

    /// <summary>高亮态（鼠标悬停或键盘选中时为 true；由宿主设置）。</summary>
    public static readonly DependencyProperty IsHighlightedProperty = DependencyProperty.Register(
        nameof(IsHighlighted), typeof(bool), typeof(TrayMenuItem), new PropertyMetadata(false));

    /// <summary>被点击 / 回车（宿主据此执行并关菜单）。</summary>
    public event EventHandler? Invoked;

    /// <summary>请求展开子菜单（悬停 / 右键 / 回车）。</summary>
    public event EventHandler? SubmenuRequested;

    public TrayMenuItem()
    {
        // 样式在 Themes/TrayMenu.xaml；不用 DefaultStyleKey（WPF 默认样式只查 generic.xaml）。
        SetResourceReference(StyleProperty, "TrayMenuItemStyle");
        Focusable = false;
        IsTabStop = false;
    }

    /// <summary>文本。</summary>
    public string Text
    {
        get => (string)GetValue(TextProperty);
        set => SetValue(TextProperty, value);
    }

    /// <summary>图标字形。</summary>
    public string? Glyph
    {
        get => (string?)GetValue(GlyphProperty);
        set => SetValue(GlyphProperty, value);
    }

    /// <summary>勾选态。</summary>
    public bool IsChecked
    {
        get => (bool)GetValue(IsCheckedProperty);
        set => SetValue(IsCheckedProperty, value);
    }

    /// <summary>复选框样式。</summary>
    public bool CheckboxStyle
    {
        get => (bool)GetValue(CheckboxStyleProperty);
        set => SetValue(CheckboxStyleProperty, value);
    }

    /// <summary>是不是子菜单。</summary>
    public bool HasSubmenu
    {
        get => (bool)GetValue(HasSubmenuProperty);
        set => SetValue(HasSubmenuProperty, value);
    }

    /// <summary>高亮态。</summary>
    public bool IsHighlighted
    {
        get => (bool)GetValue(IsHighlightedProperty);
        set => SetValue(IsHighlightedProperty, value);
    }

    /// <summary>触发「被点击」。</summary>
    internal void RaiseInvoked() => Invoked?.Invoke(this, EventArgs.Empty);

    /// <summary>触发「请求子菜单」。</summary>
    internal void RaiseSubmenuRequested() => SubmenuRequested?.Invoke(this, EventArgs.Empty);
}
