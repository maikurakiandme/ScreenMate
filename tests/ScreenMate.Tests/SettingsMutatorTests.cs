using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 生效设置的唯一写入口（2026-12-04）。
/// 要钉的三件事：① 并发写不丢更新；② 写盘失败回滚内存；③ 草稿/提交语义（before 与 after 是两个对象）。
/// </summary>
public class SettingsMutatorTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"screenmate-mutator-{Guid.NewGuid():N}");
    private readonly string _file;
    private readonly SettingsStore _store;
    private readonly AppSettings _live = new();
    private readonly SettingsMutator _mutator;

    public SettingsMutatorTests()
    {
        Directory.CreateDirectory(_root);
        _file = Path.Combine(_root, "settings.json");
        _store = new SettingsStore(_file);
        _mutator = new SettingsMutator(_live, _store);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // 临时目录清理失败不影响测试结论。
        }
    }

    private AppSettings Reload() => _store.Load();

    [Fact]
    public void Mutate_ChangesLiveAndPersists()
    {
        _mutator.Mutate(s => s.DashboardColumns = 6);

        Assert.Equal(6, _live.DashboardColumns);
        Assert.Equal(6, Reload().DashboardColumns);
    }

    [Fact]
    public void Mutate_KeepsSameReference()
    {
        var before = _live;
        _mutator.Mutate(s => s.WallpaperPath = "x");

        Assert.Same(before, _mutator.Live);
    }

    /// <summary>并发写不丢更新：N 个线程各改一个不同的字段，最后文件里必须全都在。</summary>
    [Fact]
    public async Task Mutate_ConcurrentWrites_LoseNothing()
    {
        const int threads = 8;
        const int rounds = 25;

        var tasks = Enumerable.Range(0, threads).Select(t => Task.Run(() =>
        {
            for (var i = 0; i < rounds; i++)
            {
                _mutator.Mutate(s =>
                {
                    s.WallpaperIntervalSeconds = t + 1;
                    switch (t)
                    {
                        case 0: s.StartWithWindows = true; break;
                        case 1: s.NetProxyEnabled = false; break;
                        case 2: s.AutoTakeoverOnConnect = true; break;
                        case 3: s.LastTakeoverIntent = true; break;
                        case 4: s.ActiveSceneId = "scene-" + t; break;
                        case 5: s.SecondaryScreenId = "DISPLAY-" + t; break;
                        case 6: s.EmergencyHotkey = "Ctrl+Alt+" + t; break;
                        case 7: s.GestureModifier = "Mod" + t; break;
                    }
                });
            }
        })).ToArray();

        await Task.WhenAll(tasks);

        var reloaded = Reload();
        Assert.True(reloaded.StartWithWindows);
        Assert.False(reloaded.NetProxyEnabled);
        Assert.True(reloaded.AutoTakeoverOnConnect);
        Assert.True(reloaded.LastTakeoverIntent);
        Assert.Equal("scene-4", reloaded.ActiveSceneId);
        Assert.Equal("DISPLAY-5", reloaded.SecondaryScreenId);
        Assert.Equal("Ctrl+Alt+6", reloaded.EmergencyHotkey);
        Assert.Equal("Mod7", reloaded.GestureModifier);

        // 内存与文件必须一致（否则下次启动会「复活」旧值）。
        Assert.Equal(_live.ActiveSceneId, reloaded.ActiveSceneId);
        Assert.Equal(_live.SecondaryScreenId, reloaded.SecondaryScreenId);
    }

    /// <summary>写盘失败：生效值必须回滚成改动前的样子（不许「内存新、文件旧」）。</summary>
    [Fact]
    public void Mutate_WhenSaveFails_RollsBackLive()
    {
        _mutator.Mutate(s => s.DashboardColumns = 5);

        // 让落盘失败：把 settings.json 换成一个目录（写 .tmp / Move 会抛）。
        // 具体异常类型随系统而定（IOException / UnauthorizedAccessException），这里只关心「抛了 + 回滚了」。
        File.Delete(_file);
        Directory.CreateDirectory(_file);

        Assert.ThrowsAny<Exception>(() => _mutator.Mutate(s =>
        {
            s.DashboardColumns = 99;
            s.WallpaperPath = "不该留下";
        }));

        Assert.Equal(5, _live.DashboardColumns);
        Assert.Equal(string.Empty, _live.WallpaperPath);
    }

    [Fact]
    public void SaveDraft_DoesNotTouchLive_AndReturnsTwoDistinctObjects()
    {
        _mutator.Mutate(s => s.DashboardColumns = 4);

        var (before, draft) = _mutator.SaveDraft(s => s.DashboardColumns = 6);

        Assert.Equal(4, before.DashboardColumns);
        Assert.Equal(6, draft.DashboardColumns);
        Assert.NotSame(before, draft);
        Assert.Equal(4, _live.DashboardColumns);          // 生效值没动
        Assert.Equal(6, Reload().DashboardColumns);        // 草稿已落盘
    }

    [Fact]
    public void SaveDraft_WhenSaveFails_ThrowsAndKeepsLive()
    {
        File.Delete(_file);
        Directory.CreateDirectory(_file);

        Assert.ThrowsAny<Exception>(() => _mutator.SaveDraft(s => s.DashboardColumns = 6));
        Assert.Equal(4, _live.DashboardColumns);
    }

    [Fact]
    public void SaveAndCommit_CommitsAtomically()
    {
        var (before, draft) = _mutator.SaveAndCommit(s => s.DashboardColumns = 6);

        Assert.Equal(4, before.DashboardColumns);
        Assert.Equal(6, draft.DashboardColumns);
        Assert.Equal(6, _live.DashboardColumns);
        Assert.Equal(6, Reload().DashboardColumns);
    }

    [Fact]
    public void Commit_CopiesDraftIntoLive_WithoutChangingReference()
    {
        var (_, draft) = _mutator.SaveDraft(s => s.WallpaperPath = "wall");
        var reference = _live;

        _mutator.Commit(draft);

        Assert.Same(reference, _live);
        Assert.Equal("wall", _live.WallpaperPath);
    }

    /// <summary>变更判定要靠 before / after 两个对象 —— 提交后 before 仍保持旧值。</summary>
    [Fact]
    public void AfterCommit_BeforeSnapshotStillHoldsOldValues()
    {
        var (before, draft) = _mutator.SaveAndCommit(s => s.SecondaryScreenId = "DISPLAY-2");

        Assert.Equal(string.Empty, before.SecondaryScreenId);
        Assert.Equal("DISPLAY-2", draft.SecondaryScreenId);
        Assert.True(SettingsChangePlanner.Compare(before, draft).RequiresTakeoverRestart);
    }

    [Fact]
    public void Read_SeesCommittedValues()
    {
        _mutator.SaveAndCommit(s => s.DashboardColumns = 3);

        Assert.Equal(3, _mutator.Read(s => s.DashboardColumns));
    }
}
