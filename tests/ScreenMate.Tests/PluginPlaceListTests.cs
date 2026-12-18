using System.Text.Json;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>
/// places 设置类型的地点条目模型（docs/design/42 §2.2）：解析（含旧逗号字符串兼容）/
/// 去重 / 上限 / 序列化。
/// </summary>
public class PluginPlaceListTests
{
    private static JsonElement Json(string json)
    {
        using var doc = JsonDocument.Parse(json);
        return doc.RootElement.Clone();
    }

    [Fact]
    public void Parse_Array_AutoAndPlaceEntries()
    {
        var value = Json("""
        [
          { "kind": "auto" },
          { "kind": "place", "name": "朝阳区", "region": "北京市", "lat": 39.9204, "lon": 116.4369 }
        ]
        """);

        var places = PluginPlaceList.Parse(value, allowAuto: true);

        Assert.Equal(2, places.Count);
        Assert.True(places[0].Auto);
        Assert.Equal("自动定位", places[0].Label);
        Assert.False(places[1].Auto);
        Assert.Equal("朝阳区", places[1].Name);
        Assert.Equal("北京市", places[1].Region);
        Assert.Equal("北京市 · 朝阳区", places[1].Label);
        Assert.True(places[1].HasCoordinates);
        Assert.Equal(39.9204, places[1].Lat);
        Assert.Equal(116.4369, places[1].Lon);
    }

    [Fact]
    public void Parse_Array_DropsUnsupportedAutoAndInvalidEntries()
    {
        var value = Json("""
        [
          { "kind": "auto" },
          { "kind": "place", "name": "", "lat": 1, "lon": 2 },
          { "kind": "place", "name": "越界", "lat": 999, "lon": 2 },
          { "kind": "place", "name": "只有名称" },
          "not-an-object"
        ]
        """);

        var places = PluginPlaceList.Parse(value, allowAuto: false);

        var only = Assert.Single(places);
        Assert.Equal("只有名称", only.Name);
        Assert.False(only.HasCoordinates);
    }

    [Fact]
    public void Parse_Array_DedupesSameCoordinates()
    {
        var value = Json("""
        [
          { "kind": "place", "name": "成都", "lat": 30.66667, "lon": 104.06667 },
          { "kind": "place", "name": "成都市区", "lat": 30.66668, "lon": 104.06668 }
        ]
        """);

        var places = PluginPlaceList.Parse(value, allowAuto: true);

        Assert.Single(places);
        Assert.Equal("成都", places[0].Name);
    }

    [Fact]
    public void Parse_Array_CapsAtMaxItems()
    {
        var entries = Enumerable.Range(0, 12)
            .Select(i => $$"""{ "kind": "place", "name": "地点{{i}}", "lat": {{20 + i}}, "lon": {{100 + i}} }""");
        var value = Json("[" + string.Join(",", entries) + "]");

        var places = PluginPlaceList.Parse(value, allowAuto: true);

        Assert.Equal(PluginStandard.MaxPlaceItems, places.Count);
    }

    [Fact]
    public void ParseLegacy_CommaString_AutoAliasesAndNamedEntries()
    {
        var places = PluginPlaceList.ParseLegacy("自动定位，上海、 杭州;auto\n成都", allowAuto: true);

        Assert.Equal(4, places.Count);
        Assert.True(places[0].Auto);
        Assert.Equal("上海", places[1].Name);
        Assert.False(places[1].HasCoordinates);
        Assert.Equal("杭州", places[2].Name);
        Assert.Equal("成都", places[3].Name);
        Assert.Single(places, p => p.Auto);
    }

    [Fact]
    public void ParseLegacy_DropsAutoWhenNotAllowed()
    {
        var places = PluginPlaceList.ParseLegacy("自动定位，上海", allowAuto: false);

        var only = Assert.Single(places);
        Assert.Equal("上海", only.Name);
    }

    [Fact]
    public void Parse_LegacyStringValue_IsTreatedAsLegacyList()
    {
        var places = PluginPlaceList.Parse(Json("\"自动定位，武侯区\""), allowAuto: true);

        Assert.Equal(2, places.Count);
        Assert.True(places[0].Auto);
        Assert.Equal("武侯区", places[1].Name);
    }

    [Fact]
    public void ToJson_WritesKindShapesAndRoundTrips()
    {
        var places = new[]
        {
            PluginPlace.AutoPlace,
            new PluginPlace(false, "成都", "四川", 30.66667, 104.06667),
        };

        var json = PluginPlaceList.ToJson(places);

        Assert.Equal(JsonValueKind.Array, json.ValueKind);
        Assert.Equal(2, json.GetArrayLength());
        Assert.Equal("auto", json[0].GetProperty("kind").GetString());
        var place = json[1];
        Assert.Equal("place", place.GetProperty("kind").GetString());
        Assert.Equal("成都", place.GetProperty("name").GetString());
        Assert.Equal("四川", place.GetProperty("region").GetString());
        Assert.Equal(30.66667, place.GetProperty("lat").GetDouble());

        var round = PluginPlaceList.Parse(json, allowAuto: true);
        Assert.Equal(2, round.Count);
        Assert.True(round[0].Auto);
        Assert.Equal(places[1].Key, round[1].Key);
    }

    [Fact]
    public void TryAdd_RejectsDuplicateFullAndDisallowedAuto()
    {
        var places = new List<PluginPlace>();
        Assert.True(PluginPlaceList.TryAdd(places, PluginPlace.AutoPlace, allowAuto: true));
        Assert.False(PluginPlaceList.TryAdd(places, PluginPlace.AutoPlace, allowAuto: true));
        Assert.True(PluginPlaceList.TryAdd(places, new PluginPlace(false, "上海", null, 31.2, 121.4), allowAuto: true));
        Assert.False(PluginPlaceList.TryAdd(
            places,
            new PluginPlace(false, "上海浦东", null, 31.2, 121.4),
            allowAuto: true));

        var noAuto = new List<PluginPlace>();
        Assert.False(PluginPlaceList.TryAdd(noAuto, PluginPlace.AutoPlace, allowAuto: false));

        var full = new List<PluginPlace>();
        for (var i = 0; i < PluginStandard.MaxPlaceItems; i++)
        {
            Assert.True(PluginPlaceList.TryAdd(full, new PluginPlace(false, "地点" + i, null, 10 + i, 100 + i), true));
        }

        Assert.False(PluginPlaceList.TryAdd(full, new PluginPlace(false, "多出来", null, 40, 130), true));
    }

    [Fact]
    public void HasAuto_DetectsAutoEntry()
    {
        Assert.True(PluginPlaceList.HasAuto(new[] { PluginPlace.AutoPlace }));
        Assert.False(PluginPlaceList.HasAuto(new[] { new PluginPlace(false, "成都", null, 30, 104) }));
    }
}
