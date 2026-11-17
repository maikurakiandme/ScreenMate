using ScreenMate.Core.Settings;

namespace ScreenMate.Core.Tests;

public class SettingsStoreTests
{
    private static string TempPath() =>
        Path.Combine(Path.GetTempPath(), $"screenmate-test-{Guid.NewGuid():N}", "settings.json");

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var path = TempPath();
        try
        {
            var store = new SettingsStore(path);
            var settings = new AppSettings
            {
                StartWithWindows = true,
                DashboardColumns = 3,
                GestureModifier = "Ctrl",
                NetProxyEnabled = false,
            };

            store.Save(settings);
            var loaded = store.Load();

            Assert.True(loaded.StartWithWindows);
            Assert.Equal(3, loaded.DashboardColumns);
            Assert.Equal("Ctrl", loaded.GestureModifier);
            Assert.False(loaded.NetProxyEnabled);
        }
        finally
        {
            Cleanup(path);
        }
    }

    [Fact]
    public void Load_MissingFile_ReturnsDefaults()
    {
        var store = new SettingsStore(TempPath());

        var loaded = store.Load();

        Assert.False(loaded.StartWithWindows);
        Assert.Equal(4, loaded.DashboardColumns);
        Assert.Equal("Alt", loaded.GestureModifier);
    }

    [Fact]
    public void Load_CorruptFile_ReturnsDefaults()
    {
        var path = TempPath();
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "{ not valid json !!");
            var store = new SettingsStore(path);

            var loaded = store.Load();

            Assert.Equal(4, loaded.DashboardColumns);
        }
        finally
        {
            Cleanup(path);
        }
    }

    private static void Cleanup(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (dir is not null && Directory.Exists(dir))
        {
            Directory.Delete(dir, recursive: true);
        }
    }
}
