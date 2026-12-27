using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="SceneCatalog" />：场景增删改必须<b>按 id</b> 定位。
///
/// <para>回归背景（2026-12-12 真机反馈）：设置保存走「写时复制」—— capture 收到的草稿是
/// 深拷贝，里面的 Scene 与界面上选中的不是同一个对象。旧代码按引用 <c>List.Remove(scene)</c>
/// 删草稿副本永远找不到 → 删除静默不生效（用户看到「最后一个场景不让删」）。</para>
/// </summary>
public class SceneCatalogTests
{
    private static List<Scene> MakeScenes(params string[] names)
        => names.Select(n => new Scene { Id = Guid.NewGuid().ToString("N"), Name = n }).ToList();

    [Fact]
    public void RemoveById_RemovesTheCloneWithSameId()
    {
        var live = MakeScenes("工作", "演示");
        var target = live[0];

        // 模拟写时复制：capture 操作的是草稿（深拷贝），不是 live 里的对象。
        var draft = AppSettingsClone.Clone(new AppSettings { Scenes = live }).Scenes;

        Assert.True(SceneCatalog.RemoveById(draft, target.Id));
        Assert.Single(draft);
        Assert.Equal("演示", draft[0].Name);

        // live 原封不动（草稿操作不污染生效值）。
        Assert.Equal(2, live.Count);
    }

    [Fact]
    public void RemoveById_ReturnsFalseForUnknownId()
    {
        var draft = MakeScenes("工作");

        Assert.False(SceneCatalog.RemoveById(draft, "nonexistent"));
        Assert.Single(draft);
    }

    [Fact]
    public void RemoveById_AllowsRemovingEveryScene()
    {
        // 用户要求：允许删到一个不剩，不存在「最后一个不许删」。
        var draft = MakeScenes("only");

        Assert.True(SceneCatalog.RemoveById(draft, draft[0].Id));
        Assert.Empty(draft);
    }

    [Fact]
    public void RenameById_RenamesOnlyTheMatchingScene()
    {
        var draft = MakeScenes("工作", "演示");
        var id = draft[0].Id;

        Assert.True(SceneCatalog.RenameById(draft, id, "专注"));
        Assert.Equal("专注", SceneCatalog.FindById(draft, id)!.Name);
        Assert.Equal("演示", draft[1].Name);
    }

    [Fact]
    public void UpdateById_UpdatesSnapshotButKeepsIdAndName()
    {
        var draft = MakeScenes("工作");
        var id = draft[0].Id;

        var settings = new AppSettings { DashboardColumns = 4, WallpaperPath = "new.jpg" };

        Assert.True(SceneCatalog.UpdateById(draft, id, settings, new[] { "clock", "sysmon" }));

        var updated = SceneCatalog.FindById(draft, id)!;
        Assert.Equal("工作", updated.Name);
        Assert.Equal(4, updated.DashboardColumns);
        Assert.Equal("new.jpg", updated.WallpaperPath);
        Assert.Equal(new[] { "clock", "sysmon" }, updated.PluginIds);
    }

    [Fact]
    public void FindById_IsCaseInsensitive()
    {
        var draft = MakeScenes("工作");
        var id = draft[0].Id.ToUpperInvariant();

        Assert.NotNull(SceneCatalog.FindById(draft, id));
    }

    [Fact]
    public void Resolve_先用户预设_再官方预设()
    {
        var settings = new AppSettings();
        settings.Scenes.Add(new Scene { Id = "user-1", Name = "工作" });

        Assert.Equal("user-1", SceneCatalog.Resolve(settings, "工作", null)!.Id);
        Assert.Equal("user-1", SceneCatalog.Resolve(settings, "user-1", null)!.Id);

        var official = SceneCatalog.Resolve(settings, "舷窗", null);
        Assert.NotNull(official);
        Assert.Equal(OfficialScenes.CockpitId, official!.Id);

        // CSS 视口未知（无副屏）时回退 1920×1080 的自由布局。
        Assert.Equal(LayoutModes.Free, official.LayoutMode);
        Assert.Equal(4, official.Layout.Count);
    }
}
