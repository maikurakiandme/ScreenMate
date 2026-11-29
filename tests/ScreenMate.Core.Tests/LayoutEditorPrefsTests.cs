using System.Text.Json;
using ScreenMate.Core.Bridge;
using ScreenMate.Core.Settings;
using Xunit;

namespace ScreenMate.Core.Tests;

/// <summary>布局编辑器偏好（layout.prefs 参数解析与密度白名单，docs/design/23）。</summary>
public class LayoutEditorPrefsTests
{
    [Theory]
    [InlineData("coarse", "coarse")]
    [InlineData("normal", "normal")]
    [InlineData("fine", "fine")]
    public void NormalizeDensity_认可三档(string input, string expected)
        => Assert.Equal(expected, LayoutEditorPrefs.NormalizeDensity(input));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("COARSE")]
    [InlineData("huge")]
    public void NormalizeDensity_其余一律回退标准档(string? input)
        => Assert.Equal(LayoutGridDensities.Normal, LayoutEditorPrefs.NormalizeDensity(input));

    [Fact]
    public void ParseLayoutEditorPrefs_解析布尔与密度()
    {
        var json = JsonDocument.Parse("""{ "gridVisible": false, "snapEnabled": true, "density": "fine" }""");

        var prefs = BridgeParameters.ParseLayoutEditorPrefs(json.RootElement);

        Assert.False(prefs.GridVisible);
        Assert.True(prefs.SnapEnabled);
        Assert.Equal("fine", prefs.Density);
    }

    [Fact]
    public void ParseLayoutEditorPrefs_非法值回退默认()
    {
        var json = JsonDocument.Parse("""{ "gridVisible": "yes", "snapEnabled": 1, "density": "huge" }""");

        var prefs = BridgeParameters.ParseLayoutEditorPrefs(json.RootElement);

        Assert.True(prefs.GridVisible);   // 类型不符 → 保持默认
        Assert.True(prefs.SnapEnabled);
        Assert.Equal(LayoutGridDensities.Normal, prefs.Density); // 白名单外 → 标准档
    }

    [Fact]
    public void ParseLayoutEditorPrefs_非对象参数返回默认()
    {
        var json = JsonDocument.Parse("""[1, 2, 3]""");

        var prefs = BridgeParameters.ParseLayoutEditorPrefs(json.RootElement);

        Assert.True(prefs.GridVisible);
        Assert.True(prefs.SnapEnabled);
        Assert.Equal(LayoutGridDensities.Normal, prefs.Density);
    }
}
