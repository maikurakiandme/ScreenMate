using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 托盘菜单的内容状态（每次打开菜单时取最新）。
/// </summary>
/// <param name="Displays">可用副屏列表。</param>
/// <param name="SelectedDisplayId">当前接管的副屏 id。</param>
/// <param name="HasLayoutEdit">是否提供「编辑布局」。</param>
/// <param name="LayoutEditing">是否正在编辑副屏布局（「编辑布局」变成「退出编辑」）。</param>
/// <param name="HasHosting">是否提供「托管模式」开关。</param>
/// <param name="HostingActive">托管模式是否开启（「托管模式」的勾选态）。</param>
public sealed record TrayMenuState(
    IReadOnlyList<DisplayInfo> Displays,
    string SelectedDisplayId,
    bool HasLayoutEdit,
    bool LayoutEditing = false,
    bool HasHosting = false,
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
        // 「接管模式」「托管应用 / 导入插件 / 内容预设」「日志」与「开发模式」不进菜单（2026-12-12 / 12-13 用户要求）：
        // 左键点托盘图标切换接管（图标两色已标示状态）；其余在设置里都有、不是日常动作 → 菜单只留日常动作。
        var items = new List<TrayMenuItem>
        {
            new("reload", "刷新副屏", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Refresh),
        };

        if (state.HasLayoutEdit)
        {
            items.Add(new("layout-edit", state.LayoutEditing ? "退出编辑" : "编辑布局", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Grid));
        }

        if (state.HasHosting)
        {
            items.Add(new("hosted-mode", "托管模式", TrayMenuItemKind.Toggle, IsChecked: state.HostingActive, CheckboxStyle: true));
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

        // 「设置」紧挨「退出」上方（2026-12-13 用户要求）：底部一组 ─── / 设置 / 退出。
        // 「日志」与「开发模式」不放菜单里（2026-12-12 用户要求）：普通用户用不到，
        // 在设置 → 关于 → 开发者。菜单只留日常动作。
        items.Add(new("settings", "设置", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Settings));
        items.Add(new("exit", "退出", TrayMenuItemKind.Command, Glyph: TrayMenuGlyphs.Power));

        return items;
    }
}
