namespace ScreenMate.Plugins;

/// <summary>
/// 插件显示顺序的唯一实现（2026-12-04 从 App 层下沉）。
///
/// <para><b>为什么要有这一层</b>：同一条排序规则此前在 App 层写了两份
/// （组合根的 <c>EnabledPluginIdsInUiOrder</c> 与设置窗口的 <c>LoadPluginStates</c>），
/// 两份都没有测试 —— 而 App（WPF）层没有任何自动化测试。规则一旦在两边走偏，
/// 表现是「设置里排的顺序和副屏上显示的不一样」，用户能看出来但没人能提前拦住。</para>
///
/// <para><b>规则</b>（与既有行为逐字一致，不改语义）：
/// ① 按 <c>PluginOrder</c> 里的位置升序；<b>不在 order 里的排到最后</b>；
/// ② 同位置（新装的插件）按 id 字典序（不区分大小写）兜底，保证顺序稳定；
/// ③ id 比较一律不区分大小写。</para>
/// </summary>
public static class PluginOrderResolver
{
    /// <summary>把已安装的插件 id 按显示顺序排好（不过滤禁用）。</summary>
    /// <param name="installedIds">已安装插件的 id（任意顺序）。</param>
    /// <param name="order">用户排的顺序（<c>AppSettings.PluginOrder</c>）。</param>
    public static IReadOnlyList<string> Sort(
        IEnumerable<string> installedIds,
        IReadOnlyList<string>? order)
    {
        var orderList = order ?? Array.Empty<string>();

        return installedIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Select(id => (Id: id, Index: IndexOf(orderList, id)))
            .OrderBy(x => x.Index)
            .ThenBy(x => x.Id, StringComparer.OrdinalIgnoreCase)
            .Select(x => x.Id)
            .ToList();
    }

    /// <summary>按显示顺序取「已启用」的插件 id（场景快照、托盘、仪表盘清单都用它）。</summary>
    public static IReadOnlyList<string> EnabledInUiOrder(
        IEnumerable<string> installedIds,
        IReadOnlyList<string>? order,
        IEnumerable<string>? disabledIds)
    {
        var disabled = new HashSet<string>(
            disabledIds ?? Array.Empty<string>(),
            StringComparer.OrdinalIgnoreCase);

        return Sort(installedIds, order)
            .Where(id => !disabled.Contains(id))
            .ToList();
    }

    /// <summary>id 在 order 里的位置；不在里面返回 <see cref="int.MaxValue"/>（排到最后）。</summary>
    private static int IndexOf(IReadOnlyList<string> order, string id)
    {
        for (var i = 0; i < order.Count; i++)
        {
            if (string.Equals(order[i], id, StringComparison.OrdinalIgnoreCase))
            {
                return i;
            }
        }

        return int.MaxValue;
    }
}
