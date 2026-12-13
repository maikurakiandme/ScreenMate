using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 托盘菜单的内容状态（每次打开菜单时取最新）。
/// </summary>
/// <param name="Scenes">场景列表。</param>
/// <param name="ActiveSceneId">当前场景 id。</param>
/// <param name="Displays">可用副屏列表。</param>
/// <param name="SelectedDisplayId">当前接管的副屏 id。</param>
/// <param name="HasLayoutEdit">是否提供「编辑布局」。</param>
/// <param name="HasImportPlugin">是否提供「导入插件」。</param>
/// <param name="LayoutEditing">是否正在编辑副屏布局（「编辑布局」变成「退出编辑」）。</param>
/// <param name="HasHostedApps">是否提供「托管应用」（选应用入口）。</param>
/// <param name="HostingActive">托管模式是否开启（「托管模式」的勾选态）。</param>
public sealed record TrayMenuState(
    IReadOnlyList<Scene> Scenes,
    string ActiveSceneId,
    IReadOnlyList<DisplayInfo> Displays,
    string SelectedDisplayId,
    bool HasLayoutEdit,
    bool HasImportPlugin,
    bool LayoutEditing = false,
    bool HasHostedApps = false,
    bool HostingActive = false);

/// <summary>
/// 托盘菜单构建器：状态 → 菜单项列表（纯函数，有单测）。
///
/// <para>两种画法共用这一份内容：WPF 的 Fluent 菜单（默认）与 WinForms 回退菜单。</para>
///
/// <para><b>文案规范</b>：条目文字一律<b>2~4 字</b>，不加省略号、不加状态后缀
/// —— 菜单是「扫一眼就要找到入口」的地方，长的句子既占宽又读不出来
/// （「重新加载副屏内容」→「刷新副屏」、「打开日志目录」→「打开日志」）。
/// 有一行测试盯着这条规范。</para>
/// </summary>
public static class TrayMenuBuilder
{
    /// <summary>构建菜单项。</summary>
    /// <param name="state">当前状态。</param>
    /// <returns>菜单项（按显示顺序）。</returns>
    public static IReadOnlyList<TrayMenuItem> Build(TrayMenuState state)
    {
        // 「接管模式」不进菜单（2026-12-12 用户要求）：左键点托盘图标就能切换，
        // 图标两色（空心 / 实心）已经标示当前状态 —— 菜单里再放一个开关是冗余的。
        var items = new List<TrayMenuItem>
        {
            new("reload", "刷新副屏", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Refresh),
        };

        if (state.HasLayoutEdit)
        {
            items.Add(new("layout-edit", state.LayoutEditing ? "退出编辑" : "编辑布局", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Grid));
        }

        if (state.HasImportPlugin)
        {
            items.Add(new("import-plugin", "导入插件", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Add));
        }

        // 托管应用（2026-12-12 重做）：「托管应用」选目标应用（可反复点、多选），
        // 「托管模式」开关托管（与接管模式互斥，勾选态标示）。
        if (state.HasHostedApps)
        {
            items.Add(new("hosted-apps", "托管应用", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Monitor));
            items.Add(new("hosted-mode", "托管模式", TrayMenuItemKind.Toggle, IsChecked: state.HostingActive, CheckboxStyle: true));
        }

        items.Add(new("settings", "设置", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Settings));

        if (state.Scenes.Count > 0)
        {
            var children = state.Scenes
                .Select(scene => new TrayMenuItem(
                    "scene:" + scene.Id,
                    scene.Name,
                    TrayMenuItemKind.Toggle,
                    IsChecked: string.Equals(scene.Id, state.ActiveSceneId, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            // 「内容预设」是设置页里的叫法（v1.15.0 起），托盘里保持一致（4 字，仍在 2~4 字规范内）。
            items.Add(new("scenes", "内容预设", TrayMenuItemKind.Submenu, Glyph: TrayMenuGlyphs.Scenes, Children: children));
        }

        // 只支持一块外屏，但系统里可能列出多块 → 多于一块时才给「选择副屏」子菜单。
        if (state.Displays.Count > 1)
        {
            var children = state.Displays
                .Select(display => new TrayMenuItem(
                    "display:" + display.Id,
                    display.Label,
                    TrayMenuItemKind.Toggle,
                    IsChecked: string.Equals(display.Id, state.SelectedDisplayId, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            items.Add(new("displays", "选择副屏", TrayMenuItemKind.Submenu, Children: children));
        }

        items.Add(TrayMenuItem.Separator);

        // 「日志」与「开发模式」不放菜单里（2026-12-12 用户要求）：普通用户用不到，
        // 在设置 → 关于 → 开发者。菜单只留日常动作。
        items.Add(new("exit", "退出", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Power));

        return items;
    }
}
