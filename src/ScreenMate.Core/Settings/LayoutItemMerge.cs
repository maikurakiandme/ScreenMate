namespace ScreenMate.Core.Settings;

/// <summary>
/// 合并「页面回传的布局」与「已保存的布局」，保住**这次没渲染出来**的插件的位置。
///
/// <para><b>为什么需要它</b>：副屏编辑模式的保存走「页面实际渲染出来的卡片」快照
/// （<c>layout.save</c>，页面按 DOM 量位置）。于是：
/// ① 某个插件这次因为加载失败 / 刷新竞态 / 插件源异常而没挂载 → 快照里没有它；
/// ② 用户点了叉号禁用它 → 它也不在快照里。
/// 两种情况在页面上长得一样，但处理方式相反：
/// ① 是**意外**，直接整份覆盖会悄悄丢掉用户摆好的位置；
/// ② 是**明确意图**，位置就该清掉（以后再加回来重新找空位）。</para>
///
/// <para>页面说不清「缺席」到底是哪一种，所以判定放在宿主这边（宿主知道禁用名单与已安装名单）：
/// <list type="bullet">
/// <item>id 在禁用名单里 → 用户明确禁用 → 丢位置；</item>
/// <item>id 已卸载 → 卡片不会再出现 → 丢位置；</item>
/// <item>其它（已安装、没禁用、只是这次没渲染出来）→ 保留原位置。</item>
/// </list></para>
/// </summary>
public static class LayoutItemMerge
{
    /// <summary>布局里唯一非插件的条目（壁纸层）。</summary>
    public const string WallpaperId = "wallpaper";

    /// <summary>合并布局条目。</summary>
    /// <param name="incoming">页面回传的条目（实际渲染出来的卡片）。</param>
    /// <param name="existing">已保存的条目。</param>
    /// <param name="installedPluginIds">当前已安装的插件 id（内置 + 用户插件，含被禁用的）。</param>
    /// <param name="disabledPluginIds">被禁用的插件 id。</param>
    /// <returns>合并后的条目（页面条目在前，保留的旧条目追加在后）。</returns>
    public static List<LayoutItem> Merge(
        IReadOnlyList<LayoutItem> incoming,
        IReadOnlyList<LayoutItem> existing,
        IReadOnlyCollection<string> installedPluginIds,
        IReadOnlyCollection<string> disabledPluginIds)
    {
        ArgumentNullException.ThrowIfNull(incoming);
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(installedPluginIds);
        ArgumentNullException.ThrowIfNull(disabledPluginIds);

        var result = incoming.ToList();
        var present = new HashSet<string>(
            incoming.Select(i => i.PluginId),
            StringComparer.OrdinalIgnoreCase);

        var installed = new HashSet<string>(installedPluginIds, StringComparer.OrdinalIgnoreCase);
        var disabled = new HashSet<string>(disabledPluginIds, StringComparer.OrdinalIgnoreCase);

        foreach (var item in existing)
        {
            var id = item.PluginId;
            if (string.IsNullOrWhiteSpace(id))
            {
                continue;
            }

            if (present.Contains(id))
            {
                continue;
            }

            // 壁纸不是插件 → 永远保留。
            if (string.Equals(id, WallpaperId, StringComparison.OrdinalIgnoreCase))
            {
                result.Add(item);
                continue;
            }

            // 用户明确禁用 → 位置清掉（以后再加回来重新找空位）。
            if (disabled.Contains(id))
            {
                continue;
            }

            // 已卸载 → 卡片不会再出现 → 位置没有意义。
            if (!installed.Contains(id))
            {
                continue;
            }

            // 已安装、没禁用、只是这次没渲染出来（加载失败 / 刷新竞态）→ 保留原位置。
            result.Add(item);
        }

        return result;
    }
}
