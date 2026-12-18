using ScreenMate.Core.Places;

namespace ScreenMate.Tests;

/// <summary>地点候选搜索的解析规则（离线 fixture，不依赖实时网络）。</summary>
public class PlaceSearchTests
{
    private const string OpenMeteoChengdu = """
    {
      "results": [
        { "name": "成都", "latitude": 30.66667, "longitude": 104.06667, "country": "中国", "admin1": "四川", "admin2": "成都市" },
        { "name": "成都", "latitude": 26.983, "longitude": 114.207, "country": "中国", "admin1": "江西", "admin2": "吉安市" },
        { "name": "上海", "latitude": 31.22222, "longitude": 121.45806, "country": "中国", "admin1": "上海市", "admin2": "上海市" },
        { "name": "", "latitude": 10, "longitude": 10 },
        { "name": "坏坐标", "latitude": 999, "longitude": 10 }
      ]
    }
    """;

    private const string PhotonChaoyang = """
    {
      "features": [
        {
          "properties": { "name": "朝阳区", "city": "北京市", "country": "中国", "type": "district", "osm_value": "city" },
          "geometry": { "coordinates": [116.4369, 39.9204] }
        },
        {
          "properties": { "name": "朝阳区", "city": "长春市", "state": "吉林省", "country": "中国", "type": "district", "osm_value": "district" },
          "geometry": { "coordinates": [125.2705, 43.8477] }
        },
        {
          "properties": { "name": "朝阳区街道", "city": "绥化市", "state": "黑龙江省", "country": "中国", "type": "street", "osm_value": "residential" },
          "geometry": { "coordinates": [125.9956, 46.0620] }
        },
        {
          "properties": { "name": "某小区", "city": "北京市", "country": "中国", "type": "house", "osm_value": "residential" },
          "geometry": { "coordinates": [116.4, 39.9] }
        }
      ]
    }
    """;

    private const string PhotonShanghai = """
    {
      "features": [
        {
          "properties": { "name": "上海市", "country": "中国", "type": "state", "osm_value": "state" },
          "geometry": { "coordinates": [121.4691, 31.2272] }
        },
        {
          "properties": { "name": "上海市", "city": "黄浦区", "state": "上海市", "country": "中国", "type": "district", "osm_value": "city" },
          "geometry": { "coordinates": [121.4844, 31.2317] }
        },
        {
          "properties": { "name": "上海某园区", "city": "浦东新区", "state": "上海市", "country": "中国", "type": "locality", "osm_value": "commercial" },
          "geometry": { "coordinates": [121.6, 31.2] }
        }
      ]
    }
    """;

    [Fact]
    public void OpenMeteo_ParsesRegionAndFiltersInvalidRows()
    {
        var items = PlaceSearchFormat.ParseOpenMeteo(OpenMeteoChengdu);

        Assert.Equal(3, items.Count);
        Assert.Equal("成都", items[0].Name);
        Assert.True(items[0].Region == "四川", "去掉被名称包含的成都市与中国");
        Assert.Equal("四川 · 成都", items[0].Label);
        Assert.Equal(30.66667, items[0].Lat);
        Assert.Equal("江西 · 吉安市 · 成都", items[1].Label);
        Assert.Equal("上海", items[2].Name);
        Assert.True(items[2].Region.Length == 0, "行政区与名称重复时地区为空");
    }

    [Fact]
    public void OpenMeteo_EmptyOrMalformed_ReturnsEmpty()
    {
        Assert.Empty(PlaceSearchFormat.ParseOpenMeteo("not json"));
        Assert.Empty(PlaceSearchFormat.ParseOpenMeteo("{}"));
        Assert.Empty(PlaceSearchFormat.ParseOpenMeteo("""{ "results": [] }"""));
    }

    [Fact]
    public void Photon_KeepsAdminAreasAndDropsPoiAndHouses()
    {
        var items = PlaceSearchFormat.ParsePhoton(PhotonChaoyang);

        Assert.Equal(2, items.Count);
        Assert.Equal("朝阳区", items[0].Name);
        Assert.Equal("北京市", items[0].Region);
        Assert.Equal(39.9204, items[0].Lat);
        Assert.Equal("朝阳区", items[1].Name);
        Assert.True(items[1].Region == "吉林省 · 长春市", "同名不同地（相距远）都保留");
    }

    [Fact]
    public void Photon_DedupesSameNameNearbyAndSkipsCountryWhenOtherPartsExist()
    {
        var items = PlaceSearchFormat.ParsePhoton(PhotonShanghai);

        var only = Assert.Single(items);
        Assert.Equal("上海市", only.Name);
        Assert.True(only.Region.Length == 0, "只有中国时地区为空");
    }

    [Fact]
    public void Photon_ForeignPlace_KeepsCountryInRegion()
    {
        const string json = """
        {
          "features": [
            {
              "properties": { "name": "Paris", "state": "Île-de-France", "country": "France", "type": "city", "osm_value": "city" },
              "geometry": { "coordinates": [2.35, 48.85] }
            }
          ]
        }
        """;

        var only = Assert.Single(PlaceSearchFormat.ParsePhoton(json));

        Assert.Equal("Île-de-France · France", only.Region);
        Assert.Equal("Île-de-France · France · Paris", only.Label);
    }

    [Fact]
    public void Parse_RespectsLimit()
    {
        var items = PlaceSearchFormat.ParseOpenMeteo(OpenMeteoChengdu, limit: 1);

        Assert.Single(items);
    }

    [Theory]
    [InlineData("成都", true)]
    [InlineData("Tokyo", false)]
    [InlineData("", false)]
    [InlineData("Mixed 成都", true)]
    public void ContainsCjk_DetectsChineseQueries(string query, bool expected)
    {
        Assert.Equal(expected, PlaceSearchService.ContainsCjk(query));
    }
}
