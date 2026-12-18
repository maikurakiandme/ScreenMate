using ScreenMate.Content;
using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="NetworkWallpaperSources" />：网络壁纸下载计划（国内来源 / UHD 回退 / 关键词过滤 / 旧枚举归一化）。
/// </summary>
public class NetworkWallpaperSourcesTests
{
    private const string BingJson = """
        {"images":[
          {"startdate":"20261217","url":"/th?id=OHR.A_1920x1080.jpg&rf=LaDigue_1920x1080.jpg&pid=hp",
           "urlbase":"/th?id=OHR.A_ZH-CN1","copyright":"某地 (© Someone/Getty)","title":"标题1"},
          {"startdate":"20261216","url":"/th?id=OHR.B_1920x1080.jpg&rf=x.jpg&pid=hp",
           "urlbase":"/th?id=OHR.B_ZH-CN2","copyright":"某地二 (© Other)","title":"标题2"},
          {"startdate":"20261215","url":"/th?id=OHR.C_1920x1080.jpg&rf=x.jpg&pid=hp",
           "urlbase":"/th?id=OHR.C_ZH-CN3","copyright":"某地三 (© Third)","title":"战争与军事"}
        ]}
        """;

    private const string BirdPaperJson = """
        {"errno":0,"msg":"","data":{"total_count":2000,"total_page":125,"pageno":1,"count":16,"list":[
          {"id":"1001","author":"摄影甲","category":"风景大片","tag":"山峰,云海",
           "url":"http://cdn-hsyq-static.shanhutech.cn/bizhi/staticwp/202612/a.jpg"},
          {"id":"1002","author":"摄影乙","category":"风景大片","tag":"政治,选举",
           "url":"http://cdn-hsyq-static.shanhutech.cn/bizhi/staticwp/202612/b.png"},
          {"id":"1003","author":"摄影丙","category":"风景大片","tag":"湖泊",
           "url":"https://cdn-hsyq-static.shanhutech.cn/bizhi/staticwp/202612/c.webp"}
        ]}}
        """;

    [Fact]
    public void ParseBing_UsesUhdWithFallbackAndCredits()
    {
        var plans = NetworkWallpaperSources.ParseBing(BingJson);

        Assert.Equal(2, plans.Count); // 第三条标题命中屏蔽词（战争/军事）被过滤
        Assert.Equal("https://cn.bing.com/th?id=OHR.A_ZH-CN1_UHD.jpg", plans[0].Url);
        Assert.Equal("https://cn.bing.com/th?id=OHR.A_1920x1080.jpg&rf=LaDigue_1920x1080.jpg&pid=hp", plans[0].FallbackUrl);
        Assert.Equal("bing-20261217.jpg", plans[0].FileName);
        Assert.Contains("标题1", plans[0].Credit);
        Assert.Contains("某地", plans[0].Credit);
    }

    [Fact]
    public void ParseBing_GarbageReturnsEmpty()
    {
        Assert.Empty(NetworkWallpaperSources.ParseBing("not json"));
        Assert.Empty(NetworkWallpaperSources.ParseBing(null));
        Assert.Empty(NetworkWallpaperSources.ParseBing("{}"));
    }

    [Fact]
    public void ParseBirdPaper_UpgradesHttpsAndFiltersBlockedTags()
    {
        var plans = NetworkWallpaperSources.ParseBirdPaper(WallpaperNetworkSource.BirdPaperScenery, BirdPaperJson);

        Assert.Equal(2, plans.Count);
        Assert.Equal("https://cdn-hsyq-static.shanhutech.cn/bizhi/staticwp/202612/a.jpg", plans[0].Url);
        Assert.Equal("http://cdn-hsyq-static.shanhutech.cn/bizhi/staticwp/202612/a.jpg", plans[0].FallbackUrl);
        Assert.Equal("bp-9-1001.jpg", plans[0].FileName);
        Assert.Contains("风景大片", plans[0].Credit);
        Assert.Equal("bp-9-1003.webp", plans[1].FileName);
        Assert.Null(plans[1].FallbackUrl); // 本来就是 https
    }

    [Fact]
    public void ParseBirdPaper_RejectsForeignOrLanImageHosts()
    {
        const string json = """
            {"data":{"list":[
              {"id":"1","author":"a","category":"风景大片","tag":"山","url":"http://127.0.0.1/a.jpg"},
              {"id":"2","author":"b","category":"风景大片","tag":"山","url":"http://192.168.1.9/b.jpg"},
              {"id":"3","author":"c","category":"风景大片","tag":"山","url":"https://evil.example.com/c.jpg"},
              {"id":"4","author":"d","category":"风景大片","tag":"山","url":"https://cdn-hsyq-static.shanhutech.cn/ok.jpg"}
            ]}}
            """;
        var plans = NetworkWallpaperSources.ParseBirdPaper(WallpaperNetworkSource.BirdPaperScenery, json);
        Assert.Single(plans);
        Assert.Contains("cdn-hsyq-static.shanhutech.cn", plans[0].Url);
    }

    [Fact]
    public void ParseBirdPaper_GarbageReturnsEmpty()
    {
        Assert.Empty(NetworkWallpaperSources.ParseBirdPaper(WallpaperNetworkSource.BirdPaperScenery, "{oops"));
        Assert.Empty(NetworkWallpaperSources.ParseBirdPaper(WallpaperNetworkSource.BirdPaperScenery, "\"str\""));
        Assert.Empty(NetworkWallpaperSources.ParseBirdPaper(WallpaperNetworkSource.BingDaily, BirdPaperJson));
    }

    [Fact]
    public void IndexUrlFor_BingAndBirdPaper()
    {
        var today = new DateTime(2026, 12, 18);
        Assert.Equal(NetworkWallpaperSources.BingIndexUrl, NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BingDaily, today));
        Assert.Null(NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.None, today));

        var a = NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BirdPaperScenery, today, 0);
        var b = NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BirdPaperScenery, today, 1);
        Assert.NotNull(a);
        Assert.NotNull(b);
        Assert.Contains("cids=9", a);
        Assert.NotEqual(a, b); // 手动刷新换页
        Assert.Contains("cids=15", NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BirdPaperFresh, today)!);
        Assert.Contains("cids=14", NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.BirdPaperAnimals, today)!);
    }

    [Fact]
    public void LegacySourcesNormalizeToDomesticOnes()
    {
        Assert.Equal(WallpaperNetworkSource.BirdPaperScenery, NetworkWallpaperSources.NormalizeSource(WallpaperNetworkSource.PicsumRandom));
        Assert.Equal(WallpaperNetworkSource.BingDaily, NetworkWallpaperSources.NormalizeSource(WallpaperNetworkSource.NasaEpic));
        Assert.Equal(WallpaperNetworkSource.BirdPaperFresh, NetworkWallpaperSources.NormalizeSource(WallpaperNetworkSource.BirdPaperFresh));
        Assert.Equal(WallpaperNetworkSource.None, NetworkWallpaperSources.NormalizeSource(WallpaperNetworkSource.None));

        // 旧枚举也走新来源的清单地址（不会去拉 Picsum / NASA）
        var today = new DateTime(2026, 12, 18);
        Assert.Contains("cids=9", NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.PicsumRandom, today)!);
        Assert.Equal(NetworkWallpaperSources.BingIndexUrl, NetworkWallpaperSources.IndexUrlFor(WallpaperNetworkSource.NasaEpic, today));
    }

    [Fact]
    public void Plan_NoneSourceHasNoPlans()
    {
        Assert.Empty(NetworkWallpaperSources.Plan(WallpaperNetworkSource.None, null, DateTime.Today));
        Assert.Empty(NetworkWallpaperSources.Plan(WallpaperNetworkSource.BirdPaperScenery, null, DateTime.Today));
    }

    [Fact]
    public void IsBlocked_MatchesPoliticsAndMilitaryKeywords()
    {
        Assert.True(NetworkWallpaperSources.IsBlocked("选举 / 政府"));
        Assert.True(NetworkWallpaperSources.IsBlocked("Military parade"));
        Assert.False(NetworkWallpaperSources.IsBlocked("雪山 湖泊 森林"));
        Assert.False(NetworkWallpaperSources.IsBlocked(null));
    }
}
