using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScreenMate.App.Themes;
using ScreenMate.Core.Themes;
using Button = System.Windows.Controls.Button;

namespace ScreenMate.App.Settings;

/// <summary>对话框的图标种类。</summary>
public enum ContentDialogKind
{
    /// <summary>信息。</summary>
    Info,

    /// <summary>警告。</summary>
    Warning,

    /// <summary>错误。</summary>
    Error,

    /// <summary>询问（是 / 否）。</summary>
    Question,
}

/// <summary>对话框的按钮组合。</summary>
public enum ContentDialogButtons
{
    /// <summary>只有「确定」。</summary>
    Ok,

    /// <summary>「是」+「否」。</summary>
    YesNo,
}

/// <summary>
/// 主题化对话框（docs/design/39 M6）。
///
/// <para><b>为什么不用 MessageBox</b>：Win32 MessageBox 的形状 / 字体 / 深浅色都不归我们管，
/// 和 Fluent 设置窗口放在一起很跳；但自己画浮层的历史事故很多（托盘层），
/// 所以这里只做「一个普通窗口 + token 化的内容」，位置 / 焦点 / 键盘全部交给 WPF。</para>
///
/// <para><b>按钮可访问名</b>保持「确定 / 是 / 否」—— 界面冒烟脚本靠它们关对话框
/// （<c>tools/smoke/common.ps1</c> 的 <c>Close-ModalDialog</c>）。</para>
/// </summary>
public partial class ContentDialog : Window
{
    private ContentDialog()
    {
        InitializeComponent();

        // Win11 材质 + 圆角；不支持的系统自动降级为实心表面（docs/design/38 §七）。
        WindowBackdrop.Apply(this, () => ThemeServiceIsDark());

        // 对话框进场：250ms 淡入（官方 durationGentle；系统关闭动画时不做，docs/design/40 §八）。
        Loaded += (_, _) => Motion.FadeIn(RootGrid, Motion.Dialog);
    }

    /// <summary>打开对话框（模态）。</summary>
    /// <param name="owner">宿主（可为 null）。</param>
    /// <param name="text">正文。</param>
    /// <param name="caption">标题。</param>
    /// <param name="kind">图标种类。</param>
    /// <param name="buttons">按钮组合。</param>
    /// <returns>点了「确定 / 是」返回 true。</returns>
    public static bool Show(
        Window? owner,
        string text,
        string caption,
        ContentDialogKind kind = ContentDialogKind.Info,
        ContentDialogButtons buttons = ContentDialogButtons.Ok)
    {
        // 标题栏固定写 ScreenMate：具体标题（caption）在内容区里再写一次，
        // 两处都写同一个词会显得重复。
        var dialog = new ContentDialog { Title = "ScreenMate" };

        dialog.TitleText.Text = string.IsNullOrWhiteSpace(caption) ? "ScreenMate" : caption;
        dialog.MessageText.Text = text;
        dialog.ApplyIcon(kind);

        var result = false;

        if (buttons == ContentDialogButtons.Ok)
        {
            dialog.ButtonRow.Children.Add(dialog.NewButton("确定", isAccent: true, isDefault: true, isCancel: true, onClick: () => result = true));
        }
        else
        {
            // 默认按钮是「否」（与原 MessageBox 的 DefaultResult.No 一致）：回车 / Esc 都不会误确认。
            dialog.ButtonRow.Children.Add(dialog.NewButton("否", isAccent: false, isDefault: true, isCancel: true, onClick: () => result = false));
            dialog.ButtonRow.Children.Add(dialog.NewButton("是", isAccent: true, isDefault: false, isCancel: false, onClick: () => result = true));
        }

        if (owner is not null && owner.IsLoaded)
        {
            dialog.Owner = owner;
        }

        dialog.ShowDialog();
        return result;
    }

    private Button NewButton(string content, bool isAccent, bool isDefault, bool isCancel, Action onClick)
    {
        var button = new Button
        {
            Content = content,
            MinWidth = 88,
            Margin = new Thickness(8, 0, 0, 0),
            IsDefault = isDefault,
            IsCancel = isCancel,
        };

        if (isAccent)
        {
            button.Style = (Style)FindResource("AccentButtonStyle");
        }

        button.Click += (_, _) =>
        {
            onClick();
            Close();
        };

        return button;
    }

    private void ApplyIcon(ContentDialogKind kind)
    {
        // 字形都渲染验证过（Segoe Fluent Icons / MDL2 Assets）。
        (IconText.Text, string brushKey) = kind switch
        {
            ContentDialogKind.Warning => ("\uE7BA", "WarningBrush"),
            ContentDialogKind.Error => ("\uE814", "DangerBrush"),
            ContentDialogKind.Question => ("\uE897", "AccentBaseBrush"),
            _ => ("\uE946", "InfoBrush"),
        };

        IconText.SetResourceReference(TextBlock.ForegroundProperty, brushKey);
    }

    /// <summary>当前是不是深色（没有主题服务时按系统读一次）。</summary>
    private static bool ThemeServiceIsDark() => !ThemeSystemProbe.IsSystemLight();
}
