using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="NetworkWallpaperSources" />：网络壁纸的下载计划（URL 构造 + 清单解析）。
/// 来源选型约束 = 零配置（不注册/不登录/不填 key），fixture 取自真实接口响应。
/// </summary>
public class NetworkWallpaperSourcesTests
{
    private const string BingJson = """
        {"images":[
          {"startdate":"20261211","url":"/th?id=OHR.A_1920x1080.jpg&rf=LaDigue_1920x1080.jpg&pid=hp","copyright":"某地 (© Someone/Getty)","title":"标题1"},
          {"startdate":"20261210","url":"/th?id=OHR.B_1920x1080.jpg&rf=x.jpg&pid=hp","copyright":"另一地 (© Other)","title":"标题2"}
        ]}
        """;

    private const string EpicJson = """
        [{"identifier":"20261210000831","caption":"Earth","image":"epic_1b_20261210000831","date":"2026-12-10 00:08:31"},
         {"identifier":"20261209000829","caption":"Earth","image":"epic_1b_20261209000829","date":"2026-12-09 00:08:29"}]
        """;

    [Fact]
    public void ParseBing_BuildsAbsoluteUrlsAndCredits()
    {
        var plans = NetworkWallpaperSources.ParseBing(BingJson);

        Assert.Equal(2, plans.Count);
        Assert.Equal("https://www.bing.com/th?id=OHR.A_1920x1080.jpg&rf=LaDigue_1920x1080.jpg&pid=hp", plans[0].Url);
        Assert.Equal("bing-20261211.jpg", plans[0].FileName);
        Assert.Equal("某地 (© Someone/Getty)", plans[0].Credit);
    }

    [Fact]
    public void ParseBing_GarbageReturnsEmpty()
    {
        Assert.Empty(NetworkWallpaperSources.ParseBing("not json"));
        Assert.Empty(NetworkWallpaperSources.ParseBing(null));
        Assert.Empty(NetworkWallpaperSources.ParseBing("{}"));
    }

    [Fact]
    public void ParseEpic_BuildsArchiveUrls()
    {
        var plans = NetworkWallpaperSources.ParseEpic(EpicJson);

        Assert.Equal(2, plans.Count);
        Assert.Equal(
            "https://epic.gsfc.nasa.gov/archive/natural/2026/12/10/png/epic_1b_20261210000831.png",
            plans[0].Url);
        Assert.Equal("epic-epic_1b_20261210000831.png", plans[0].FileName);
        Assert.Equal("NASA EPIC", plans[0].Credit);
    }

    [Fact]
    public void ParseEpic_GarbageReturnsEmpty()
    {
        Assert.Empty(NetworkWallpaperSources.ParseEpic("{oops"));
        Assert.Empty(NetworkWallpaperSources.ParseEpic("\"just a string\""));
    }

    [Fact]
    public void PlanPicsum_IsDeterministicPerDay()
    {
        var today = new DateTime(2026, 12, 12);
        var a = NetworkWallpaperSources.PlanPicsum(today);
        var b = NetworkWallpaperSources.PlanPicsum(today);

        Assert.Equal(NetworkWallpaperSources.PicsumCount, a.Count);
        Assert.Equal(a, b); // 同一天同一批（种子按日期）。
        Assert.All(a, p => Assert.Contains("20261212", p.Url, StringComparison.Ordinal));
    }

    [Fact]
    public void Plan_NoneSourceHasNoPlans()
    {
        Assert.Empty(NetworkWallpaperSources.Plan(WallpaperNetworkSource.None, null, DateTime.Today));
        Assert.Null(NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.None));
        Assert.Null(NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.PicsumRandom));
        Assert.NotNull(NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BingDaily));
        Assert.NotNull(NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.NasaEpic));
    }
}
