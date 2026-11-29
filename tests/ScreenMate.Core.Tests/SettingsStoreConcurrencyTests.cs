using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tests;

/// <summary>
/// 设置存储的健壮性（docs/design/15 §P1-3）：
/// 并发写不能损坏文件、损坏文件不能让应用起不来。
/// </summary>
public class SettingsStoreConcurrencyTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"screenmate-settings-{Guid.NewGuid():N}");

    public SettingsStoreConcurrencyTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_dir, recursive: true);
        }
        catch (IOException)
        {
            // 清理失败不影响测试结论。
        }
    }

    [Fact]
    public void Save_ConcurrentWrites_KeepFileValid()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);

        // 两个线程同时写（模拟 UI 线程保存 + 定时器落盘）。
        Parallel.For(0, 40, i =>
        {
            var settings = new AppSettings { DashboardColumns = (i % 4) + 1, EmergencyHotkey = $"Ctrl+Alt+{i}" };
            store.Save(settings);
        });

        var loaded = store.Load();
        Assert.InRange(loaded.DashboardColumns, 1, 4);
    }

    [Fact]
    public void Load_CorruptedFile_FallsBackToDefaults()
    {
        var path = Path.Combine(_dir, "settings.json");
        File.WriteAllText(path, "{ this is not json ");

        var store = new SettingsStore(path);
        var loaded = store.Load();

        Assert.Equal(4, loaded.DashboardColumns);
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var store = new SettingsStore(Path.Combine(_dir, "nope.json"));

        var loaded = store.Load();

        Assert.Equal(4, loaded.DashboardColumns);
        Assert.Equal("Ctrl+Alt+M", loaded.EmergencyHotkey);
    }

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var path = Path.Combine(_dir, "settings.json");
        var store = new SettingsStore(path);

        var settings = new AppSettings
        {
            DashboardColumns = 6,
            WallpaperPath = @"C:\wall.png",
            CursorBoundaryMode = "conservative",
            SecondaryScreenId = @"\\.\DISPLAY2",
        };
        store.Save(settings);

        var loaded = store.Load();

        Assert.Equal(6, loaded.DashboardColumns);
        Assert.Equal(@"C:\wall.png", loaded.WallpaperPath);
        Assert.Equal("conservative", loaded.CursorBoundaryMode);
        Assert.Equal(@"\\.\DISPLAY2", loaded.SecondaryScreenId);
    }
}
