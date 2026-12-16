using ScreenMate.Plugins;

namespace ScreenMate.Tests;

public class PluginHostNamesTests
{
    [Fact]
    public void HostFor_IsDeterministicAndValidHostname()
    {
        var host = PluginHostNames.HostFor("clock");

        Assert.Equal(host, PluginHostNames.HostFor("clock"));
        Assert.EndsWith(".screenmate.local", host);
        Assert.StartsWith("p-clock-", host);
        Assert.Matches("^[a-z0-9-]+(\\.[a-z0-9-]+)+$", host);
        Assert.True(host.Length <= 63);
    }

    [Fact]
    public void HostFor_DistinguishesIdsThatCollideAfterSanitizing()
    {
        // '.' 与 '_' 与 '-' 在主机名里都不能保留 → 靠哈希后缀区分，绝不能撞。
        var a = PluginHostNames.HostFor("my.plugin");
        var b = PluginHostNames.HostFor("my_plugin");
        var c = PluginHostNames.HostFor("my-plugin");

        Assert.NotEqual(a, b);
        Assert.NotEqual(b, c);
        Assert.NotEqual(a, c);
        Assert.All(new[] { a, b, c }, h => Assert.Contains("my-plugin-", h));
    }

    [Fact]
    public void HostFor_LongId_IsTruncatedButStillUnique()
    {
        var longA = "a" + new string('x', 60) + "1";
        var longB = "a" + new string('x', 60) + "2";

        var hostA = PluginHostNames.HostFor(longA);
        var hostB = PluginHostNames.HostFor(longB);

        Assert.NotEqual(hostA, hostB);
        Assert.True(hostA.Length <= 63);
        Assert.True(hostB.Length <= 63);
    }

    [Theory]
    [InlineData("Clock")]
    [InlineData("has space")]
    [InlineData("../evil")]
    [InlineData("")]
    public void HostFor_RejectsInvalidId(string id)
    {
        Assert.Throws<ArgumentException>(() => PluginHostNames.HostFor(id));
    }

    [Fact]
    public void ReadableLabel_FallsBackWhenNothingRemains()
    {
        // id 合法字符集允许数字开头（如 "1"）→ 仍然有可读标签。
        Assert.Equal("1", PluginHostNames.ReadableLabel("1"));
        Assert.Equal("plugin", PluginHostNames.ReadableLabel("___"));
    }

    [Fact]
    public void Map_ResolvesPluginIdFromHostCaseInsensitively()
    {
        var map = new PluginHostMap();
        map.Add("clock");
        map.Add("token-usage");

        var host = PluginHostNames.HostFor("clock");
        Assert.Equal("clock", map.ResolvePluginId(host));
        Assert.Equal("clock", map.ResolvePluginId(host.ToUpperInvariant()));
        Assert.Equal("token-usage", map.ResolvePluginId(PluginHostNames.HostFor("token-usage")));
        Assert.Null(map.ResolvePluginId("screenmate.local"));
        Assert.Null(map.ResolvePluginId("p-unknown-00000000.screenmate.local"));
        Assert.Equal(2, map.Count);
    }

    [Fact]
    public void Map_Rebuild_DropsRemovedPlugins()
    {
        var map = new PluginHostMap();
        map.Add("clock");
        map.Add("weather");

        map.Rebuild(new[] { "weather" });

        Assert.Null(map.ResolvePluginId(PluginHostNames.HostFor("clock")));
        Assert.Equal("weather", map.ResolvePluginId(PluginHostNames.HostFor("weather")));
        Assert.Equal(1, map.Count);
    }
}
