namespace ScreenMate.Core.Tray;

/// <summary>托盘菜单项的种类。</summary>
public enum TrayMenuItemKind
{
    /// <summary>普通命令（点一下就执行）。</summary>
    Command,

    /// <summary>开关 / 单选（带勾选态）。</summary>
    Toggle,

    /// <summary>子菜单。</summary>
    Submenu,

    /// <summary>分隔线。</summary>
    Separator,
}

/// <summary>
/// 托盘菜单项（纯数据，无 UI 依赖）。
///
/// <para><b>为什么要有这一层</b>：菜单的内容（有哪些项、谁被勾选、什么时候不出现）以前直接写在
/// WinForms 的 <c>ToolStripMenuItem</c> 里 —— 没法单测。现在内容由 <see cref="TrayMenuBuilder" />
/// 从状态算出来（纯逻辑、有单测），WPF 菜单与 WinForms 回退菜单都只是它的两种画法。</para>
/// </summary>
/// <param name="Id">稳定 id（回调按它分发，不按文本）。</param>
/// <param name="Text">显示文本。</param>
/// <param name="Kind">种类。</param>
/// <param name="IsChecked">勾选态（仅 <see cref="TrayMenuItemKind.Toggle" /> 有意义）。</param>
/// <param name="CheckboxStyle">勾选指示画成<b>复选框</b>字形（未勾 = 空框、勾选 = 打勾框，由画法层渲染）；
/// false = 沿用对勾（勾选时替换图标位，用于场景 / 副屏这类单选项）。仅 Toggle 有意义。</param>
/// <param name="IsEnabled">是否可点。</param>
/// <param name="Glyph">图标字形（Segoe Fluent Icons 码位，必须在已渲染验证清单里；可空 = 无图标）。</param>
/// <param name="Children">子菜单项（仅 <see cref="TrayMenuItemKind.Submenu" />）。</param>
public sealed record TrayMenuItem(
    string Id,
    string Text,
    TrayMenuItemKind Kind,
    bool IsChecked = false,
    bool IsEnabled = true,
    string? Glyph = null,
    IReadOnlyList<TrayMenuItem>? Children = null,
    bool CheckboxStyle = false)
{
    /// <summary>分隔线。</summary>
    public static TrayMenuItem Separator { get; } = new("separator", string.Empty, TrayMenuItemKind.Separator);
}

/// <summary>
/// 托盘菜单用到的图标字形（单一来源；单测会断言它们都在
/// <c>tools/design/icon-glyphs.json</c> 的已渲染验证清单里 —— 豆腐块只有肉眼能发现）。
/// </summary>
public static class TrayMenuGlyphs
{
    /// <summary>显示器（接管模式）。</summary>
    public const string Monitor = "\uE7F4";

    /// <summary>刷新（重新加载副屏内容）。</summary>
    public const string Refresh = "\uE72C";

    /// <summary>网格（编辑副屏布局）。</summary>
    public const string Grid = "\uE8A9";

    /// <summary>加号（导入插件）。</summary>
    public const string Add = "\uE710";

    /// <summary>齿轮（设置）。</summary>
    public const string Settings = "\uE713";

    /// <summary>文件夹（打开日志目录）。</summary>
    public const string Folder = "\uE8B7";

    /// <summary>场景。</summary>
    public const string Scenes = "\uE8F1";

    /// <summary>电源（退出）。</summary>
    public const string Power = "\uE7E8";

    /// <summary>全部字形（给单测核对用）。</summary>
    public static IReadOnlyList<string> All { get; } =
    [
        Monitor, Refresh, Grid, Add, Settings, Folder, Scenes, Power,
    ];
}
