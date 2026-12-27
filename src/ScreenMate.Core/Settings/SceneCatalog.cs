using ScreenMate.Core.Display;

namespace ScreenMate.Core.Settings;

/// <summary>
/// 场景列表的按 id 增删改（纯逻辑，有单测）。
///
/// <para><b>为什么必须按 id 而不是按引用</b>：设置保存走「写时复制」（<see cref="SettingsMutator" />），
/// capture 收到的是<b>草稿（深拷贝）</b>，里面的 Scene 与界面上选中的那个<b>不是同一个对象</b>。
/// 按引用 <c>List.Remove(scene)</c> 永远找不到 → 静默不生效（真机 bug：删除场景提示成功、
/// 列表纹丝不动）。所以场景的增删改一律在草稿里<b>按 Id 定位</b>再改。</para>
/// </summary>
public static class SceneCatalog
{
    /// <summary>
    /// 按 id / 名字解析场景：先找用户预设，再找官方预设（布局按选中副屏 / 首块副屏的 CSS 视口生成）。
    /// </summary>
    public static Scene? Resolve(AppSettings settings, string idOrName, IEnumerable<DisplayInfo>? screens)
    {
        ArgumentNullException.ThrowIfNull(settings);

        var screen = screens?.FirstOrDefault(s => string.Equals(s.Id, settings.SecondaryScreenId, StringComparison.OrdinalIgnoreCase))
            ?? screens?.FirstOrDefault();
        return settings.Scenes.FirstOrDefault(s => s.Id == idOrName)
            ?? settings.Scenes.FirstOrDefault(s => string.Equals(s.Name, idOrName, StringComparison.OrdinalIgnoreCase))
            ?? OfficialScenes.Find(idOrName, screen);
    }

    /// <summary>按 id 找场景（找不到返回 null）。</summary>
    public static Scene? FindById(IEnumerable<Scene> scenes, string id)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        return scenes.FirstOrDefault(s =>
            string.Equals(s.Id, id, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>按 id 删场景。返回是否真的删掉了。</summary>
    public static bool RemoveById(List<Scene> scenes, string id)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        var target = FindById(scenes, id);
        if (target is null)
        {
            return false;
        }

        return scenes.Remove(target);
    }

    /// <summary>按 id 改名。返回是否找到了。</summary>
    public static bool RenameById(List<Scene> scenes, string id, string name)
    {
        ArgumentNullException.ThrowIfNull(scenes);

        var target = FindById(scenes, id);
        if (target is null)
        {
            return false;
        }

        target.Name = name;
        return true;
    }

    /// <summary>按 id 用快照覆盖（保留 Id 与 Name）。返回是否找到了。</summary>
    public static bool UpdateById(List<Scene> scenes, string id, AppSettings settings, IEnumerable<string> pluginIds)
    {
        ArgumentNullException.ThrowIfNull(scenes);
        ArgumentNullException.ThrowIfNull(settings);

        var target = FindById(scenes, id);
        if (target is null)
        {
            return false;
        }

        target.UpdateFrom(settings, pluginIds);
        return true;
    }
}
