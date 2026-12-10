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
/// <param name="SimulationEnabled">「开发：模拟副屏」是否打开。</param>
/// <param name="HasLayoutEdit">是否提供「编辑副屏布局」。</param>
/// <param name="HasImportPlugin">是否提供「导入插件」。</param>
/// <param name="HasOpenLogDirectory">是否提供「打开日志目录」。</param>
public sealed record TrayMenuState(
    bool TakeoverActive,
    IReadOnlyList<Scene> Scenes,
    string ActiveSceneId,
    IReadOnlyList<DisplayInfo> Displays,
    string SelectedDisplayId,
    bool SimulationEnabled,
    bool HasLayoutEdit,
    bool HasImportPlugin,
    bool HasOpenLogDirectory);

/// <summary>
/// 托盘菜单构建器：状态 → 菜单项列表（纯函数，有单测）。
///
/// <para>两种画法共用这一份内容：WPF 的 Fluent 菜单（默认）与 WinForms 回退菜单。</para>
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
            new(
                "takeover",
                state.TakeoverActive ? "接管模式（已启用）" : "接管模式（副屏专用）",
                TrayMenuItemKind.Toggle,
                IsChecked: state.TakeoverActive,
                Glyph: TrayMenuGlyphs.Monitor),

            TrayMenuItem.Separator,

            new("reload", "重新加载副屏内容", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Refresh),
        };

        if (state.HasLayoutEdit)
        {
            items.Add(new("layout-edit", "编辑副屏布局…", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Grid));
        }

        if (state.HasImportPlugin)
        {
            items.Add(new("import-plugin", "导入插件…", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Add));
        }

        items.Add(new("settings", "设置…", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Settings));

        if (state.HasOpenLogDirectory)
        {
            items.Add(new("open-log", "打开日志目录", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Folder));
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

            items.Add(new("scenes", "场景", TrayMenuItemKind.Submenu, Glyph: TrayMenuGlyphs.Scenes, Children: children));
        }

        // 只支持一块外屏，但系统里可能列出多块 → 多于一块时才给「接管副屏」子菜单。
        if (state.Displays.Count > 1)
        {
            var children = state.Displays
                .Select(display => new TrayMenuItem(
                    "display:" + display.Id,
                    display.Label,
                    TrayMenuItemKind.Toggle,
                    IsChecked: string.Equals(display.Id, state.SelectedDisplayId, StringComparison.OrdinalIgnoreCase)))
                .ToList();

            items.Add(new("displays", "接管副屏", TrayMenuItemKind.Submenu, Children: children));
        }

        items.Add(TrayMenuItem.Separator);

        items.Add(new(
            "simulation",
            "开发：模拟副屏（无外接屏调试）",
            TrayMenuItemKind.Toggle,
            IsChecked: state.SimulationEnabled));

        items.Add(new("exit", "退出 ScreenMate", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Power));

        return items;
    }
}
