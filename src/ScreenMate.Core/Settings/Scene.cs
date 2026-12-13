namespace ScreenMate.Core.Settings;

/// <summary>
/// 副屏场景：一组内容预设（显示哪些插件 + 顺序 + 壁纸 + 列数），一键切换。
/// 语义见 docs/design/05-dashboard-scenes.md：
/// 白名单（PluginIds 列出的才显示）；场景是预设快照，运行时真相仍是 AppSettings 当前设置。
/// </summary>
public sealed class Scene
{
    /// <summary>稳定标识（生成后不变，重命名不受影响）。</summary>
    public string Id { get; set; } = Guid.NewGuid().ToString("N");

    /// <summary>显示名（如「工作」「专注」）。</summary>
    public string Name { get; set; } = "新场景";

    public int DashboardColumns { get; set; } = 4;

    /// <summary>壁纸路径：空 = 无壁纸；文件 = 单图/单视频；目录 = 轮播。</summary>
    public string WallpaperPath { get; set; } = string.Empty;

    public int WallpaperIntervalSeconds { get; set; } = 30;

    public WallpaperOrder WallpaperOrder { get; set; } = WallpaperOrder.Sequential;

    public WallpaperFit WallpaperFit { get; set; } = WallpaperFit.Cover;

    /// <summary>网络壁纸来源（快照含网络壁纸的选择）。</summary>
    public WallpaperNetworkSource WallpaperNetworkSource { get; set; } = WallpaperNetworkSource.None;

    /// <summary>显示哪些插件 + 顺序（白名单，按此顺序排；没列出的插件切换后隐藏）。</summary>
    public List<string> PluginIds { get; set; } = new();

    /// <summary>
    /// 场景名校验结果（UI 用来区分提示语气：空名 → 提示，重名 → 警告）。
    /// </summary>
    public enum SceneNameValidation
    {
        /// <summary>合法。</summary>
        Ok,

        /// <summary>名字为空。</summary>
        Empty,

        /// <summary>与其它场景重名（忽略大小写）。</summary>
        Duplicate,
    }

    /// <summary>
    /// 场景名校验：不能为空、不能与其它场景重名（忽略大小写）。
    /// 从 WPF 页面下沉到 Core 的纯逻辑（见 AGENTS.md「App 层不写可测逻辑」）。
    /// </summary>
    /// <param name="name">用户输入的名字。</param>
    /// <param name="existing">已存在的场景（重命名时要排除自己）。</param>
    /// <param name="self">正在重命名的场景（新建时传 null）。</param>
    /// <param name="error">校验失败时的中文提示（成功时为 null）。</param>
    public static SceneNameValidation ValidateName(string? name, IEnumerable<Scene> existing, Scene? self, out string? error)
    {
        var trimmed = (name ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            error = "请先在「名称」里填场景名。";
            return SceneNameValidation.Empty;
        }

        var duplicated = existing.Any(s =>
            !ReferenceEquals(s, self)
            && string.Equals(s.Name, trimmed, StringComparison.OrdinalIgnoreCase));

        if (duplicated)
        {
            error = $"已存在同名场景：{trimmed}";
            return SceneNameValidation.Duplicate;
        }

        error = null;
        return SceneNameValidation.Ok;
    }

    /// <summary>从当前设置创建场景快照（插件列表由调用方给出：启用的插件 id，按显示顺序）。</summary>
    public static Scene CreateFrom(AppSettings settings, string name, IEnumerable<string> pluginIds)
    {
        var scene = new Scene { Name = name };
        scene.UpdateFrom(settings, pluginIds);
        return scene;
    }

    /// <summary>把当前设置的快照覆盖到本场景（保留 Id 与 Name）。</summary>
    public void UpdateFrom(AppSettings settings, IEnumerable<string> pluginIds)
    {
        DashboardColumns = settings.DashboardColumns;
        WallpaperPath = settings.WallpaperPath ?? string.Empty;
        WallpaperIntervalSeconds = settings.WallpaperIntervalSeconds;
        WallpaperOrder = settings.WallpaperOrder;
        WallpaperFit = settings.WallpaperFit;
        WallpaperNetworkSource = settings.WallpaperNetworkSource;
        PluginIds = pluginIds.Where(id => !string.IsNullOrWhiteSpace(id)).ToList();
    }

    /// <summary>
    /// 把场景写回当前设置。语义：
    /// - PluginOrder = 场景 PluginIds ∩ 已安装（保留场景顺序，跳过已卸载的）；
    /// - DisabledPlugins = 已安装 − 场景 PluginIds（白名单：没列出的一律禁用）；
    /// - 壁纸/列数快照覆盖；ActiveSceneId 标记本场景。
    /// </summary>
    public void ApplyTo(AppSettings settings, IEnumerable<string> installedPluginIds)
    {
        var installed = installedPluginIds
            .Where(id => !string.IsNullOrWhiteSpace(id))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
        var installedSet = new HashSet<string>(installed, StringComparer.OrdinalIgnoreCase);

        var visible = new List<string>();
        foreach (var id in PluginIds)
        {
            if (string.IsNullOrWhiteSpace(id)
                || !installedSet.Contains(id)
                || visible.Contains(id, StringComparer.OrdinalIgnoreCase))
            {
                continue;
            }

            visible.Add(id);
        }

        settings.DashboardColumns = DashboardColumns;
        settings.WallpaperPath = WallpaperPath ?? string.Empty;
        settings.WallpaperIntervalSeconds = WallpaperIntervalSeconds;
        settings.WallpaperOrder = WallpaperOrder;
        settings.WallpaperFit = WallpaperFit;
        settings.WallpaperNetworkSource = WallpaperNetworkSource;
        settings.PluginOrder = visible;
        settings.DisabledPlugins = installed
            .Where(id => !visible.Contains(id, StringComparer.OrdinalIgnoreCase))
            .ToList();
        settings.ActiveSceneId = Id;
    }
}
