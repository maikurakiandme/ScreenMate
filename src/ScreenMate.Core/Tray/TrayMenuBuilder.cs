using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 托盘菜单的内容状态（每次打开菜单时取最新）。
/// </summary>
/// <param name="TakeoverActive">接管模式是否已启用。</param>
/// <param name="Scenes">场景列表。</param>
/// <param name="ActiveSceneId">当前场景 id。</param>
/// <param name="Displays">可用副屏列表。</param>
/// <param name="SelectedDisplayId">当前接管的副屏 id。</param>
/// <param name="SimulationEnabled">「开发模式」（模拟副屏）是否打开。</param>
/// <param name="HasLayoutEdit">是否提供「编辑布局」。</param>
/// <param name="HasImportPlugin">是否提供「导入插件」。</param>
/// <param name="HasOpenLogDirectory">是否提供「打开日志」。</param>
/// <param name="LayoutEditing">是否正在编辑副屏布局（「编辑布局」变成「退出编辑」）。</param>
public sealed record TrayMenuState(
    bool TakeoverActive,
    IReadOnlyList<Scene> Scenes,
    string ActiveSceneId,
    IReadOnlyList<DisplayInfo> Displays,
    string SelectedDisplayId,
    bool SimulationEnabled,
    bool HasLayoutEdit,
    bool HasImportPlugin,
    bool HasOpenLogDirectory,
    bool LayoutEditing = false);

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
        var items = new List<TrayMenuItem>
        {
            // 两个模式开关用复选框字形（空框 = 未启用、打勾框 = 已启用）：状态一眼可辨，
            // 勾选时图标位不再空一块（2026-12-10 用户要求）。
            new(
                "takeover",
                "接管模式",
                TrayMenuItemKind.Toggle,
                IsChecked: state.TakeoverActive,
                CheckboxStyle: true),

            TrayMenuItem.Separator,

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

        items.Add(new("settings", "设置", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Settings));

        if (state.HasOpenLogDirectory)
        {
            items.Add(new("open-log", "打开日志", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Folder));
        }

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

        items.Add(new(
            "simulation",
            "开发模式",
            TrayMenuItemKind.Toggle,
            IsChecked: state.SimulationEnabled,
            CheckboxStyle: true));

        items.Add(new("exit", "退出", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Power));

        return items;
    }
}
