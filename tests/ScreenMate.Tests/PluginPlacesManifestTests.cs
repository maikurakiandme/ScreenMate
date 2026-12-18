using System.Text.Json;
using ScreenMate.Plugins;

namespace ScreenMate.Tests;

/// <summary>manifest 的 places 设置类型（docs/design/42 §2.2）解析与校验。</summary>
public class PluginPlacesManifestTests
{
    private static string ManifestWithSetting(string settingJson) => $$"""
        {
          "id": "weather",
          "name": "天气",
          "version": "3.3.0",
          "apiVersion": 1,
          "entry": "index.js",
          "settings": [ {{settingJson}} ]
        }
        """;

    [Fact]
    public void Places_NormalizesDefaultEntries()
    {
        var json = ManifestWithSetting("""
            {
              "key": "locations",
              "type": "places",
              "label": "常看地点",
              "allowAuto": true,
              "default": [
                { "kind": "auto" },
                { "kind": "place", "name": "成都", "region": "四川", "lat": 30.66667, "lon": 104.06667 }
              ]
            }
            """);

        var manifest = PluginManifestParser.Parse(json);
        var setting = Assert.Single(manifest.Settings);

        Assert.True(setting.IsPlaces);
        Assert.True(setting.AllowAuto);
        Assert.Equal(JsonValueKind.Array, setting.Default.ValueKind);
        Assert.Equal(2, setting.Default.GetArrayLength());
        Assert.Equal("auto", setting.Default[0].GetProperty("kind").GetString());
        Assert.Equal("place", setting.Default[1].GetProperty("kind").GetString());
        Assert.Equal("成都", setting.Default[1].GetProperty("name").GetString());
        Assert.Equal("四川", setting.Default[1].GetProperty("region").GetString());
        Assert.Equal(30.66667, setting.Default[1].GetProperty("lat").GetDouble());
    }

    [Fact]
    public void Places_MissingDefault_NormalizesToEmptyArray()
    {
        var json = ManifestWithSetting("""
            { "key": "locations", "type": "places", "label": "地点", "allowAuto": true }
            """);

        var setting = Assert.Single(PluginManifestParser.Parse(json).Settings);

        Assert.Equal(JsonValueKind.Array, setting.Default.ValueKind);
        Assert.Equal(0, setting.Default.GetArrayLength());
    }

    [Theory]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "default": [{ "kind": "auto" }] }""", "allowAuto")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": "yes", "default": [{ "kind": "auto" }] }""", "allowAuto")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": true, "default": [{ "kind": "auto" }, { "kind": "auto" }] }""", "自动定位")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": true, "default": [] }""", "default")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": true, "default": "成都" }""", "default")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": true, "default": [{ "kind": "place", "name": "", "lat": 1, "lon": 2 }] }""", "name")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": true, "default": [{ "kind": "place", "name": "成都", "lat": 91, "lon": 2 }] }""", "lat")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": true, "default": [{ "kind": "place", "name": "成都", "lat": 30, "lon": 181 }] }""", "lon")]
    [InlineData("""{ "key": "p", "type": "places", "label": "地点", "allowAuto": true, "default": [{ "kind": "nope" }] }""", "kind")]
    [InlineData("""{ "key": "p", "type": "string", "label": "文本", "allowAuto": true, "default": "" }""", "allowAuto")]
    public void Places_InvalidDeclarations_AreRejected(string settingJson, string expectedMessagePart)
    {
        var ex = Assert.Throws<PluginManifestException>(() => PluginManifestParser.Parse(ManifestWithSetting(settingJson)));
        Assert.Contains(expectedMessagePart, ex.Message);
    }
}
