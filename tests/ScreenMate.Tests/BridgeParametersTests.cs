using System.Text.Json;
using ScreenMate.Core.Bridge;

namespace ScreenMate.Tests;

/// <summary>桥参数解析（页面是不可信输入源 → 解析必须自己兜底，docs/design/15 §P2-1）。</summary>
public class BridgeParametersTests
{
    [Fact]
    public void ReadString_ReturnsValue()
    {
        using var doc = JsonDocument.Parse("""{"url":"https://example.com/x"}""");

        Assert.Equal("https://example.com/x", BridgeParameters.ReadString(doc.RootElement, "url"));
    }

    [Fact]
    public void ReadString_MissingOrWrongType_ReturnsEmpty()
    {
        using var doc = JsonDocument.Parse("""{"n":42}""");

        Assert.Equal(string.Empty, BridgeParameters.ReadString(doc.RootElement, "url"));
        Assert.Equal(string.Empty, BridgeParameters.ReadString(doc.RootElement, "n"));
    }

    [Fact]
    public void ReadOptionalString_DistinguishesMissingFromEmpty()
    {
        using var doc = JsonDocument.Parse("""{"a":"","b":"x"}""");

        Assert.Null(BridgeParameters.ReadOptionalString(doc.RootElement, "missing"));
        Assert.Equal(string.Empty, BridgeParameters.ReadOptionalString(doc.RootElement, "a"));
        Assert.Equal("x", BridgeParameters.ReadOptionalString(doc.RootElement, "b"));
    }

    [Fact]
    public void ReadBool_ReadsStrictBooleanAndFallsBackOnInvalid()
    {
        using var doc = JsonDocument.Parse("""{"on":true,"off":false,"str":"true","num":1}""");

        Assert.True(BridgeParameters.ReadBool(doc.RootElement, "on"));
        Assert.False(BridgeParameters.ReadBool(doc.RootElement, "off", defaultValue: true));
        Assert.False(BridgeParameters.ReadBool(doc.RootElement, "str"));
        Assert.True(BridgeParameters.ReadBool(doc.RootElement, "num", defaultValue: true));
        Assert.False(BridgeParameters.ReadBool(doc.RootElement, "missing"));
    }

    [Fact]
    public void ParseLayoutItems_ClampsToValidRange()
    {
        using var doc = JsonDocument.Parse(
            """
            { "items": [
                { "id": "clock", "x": -0.5, "y": 0.5, "w": 2, "h": 0.1 },
                { "id": "todo", "x": 0.9, "y": 0.9, "w": 0.5, "h": 0.5 }
            ] }
            """);

        var items = BridgeParameters.ParseLayoutItems(doc.RootElement);

        Assert.Equal(2, items.Count);

        // 宽高被夹到 (0.02, 1)，位置被夹到 [0, 1 - 宽/高]
        Assert.Equal(1, items[0].W);
        Assert.Equal(0.1, items[0].H, 3);
        Assert.Equal(0, items[0].X);
        Assert.Equal(0.5, items[0].Y, 3);

        // x=0.9 + w=0.5 超过 1 → x 被夹到 1 - w = 0.5
        Assert.Equal(0.5, items[1].X, 3);
        Assert.Equal(0.5, items[1].Y, 3);
    }

    [Fact]
    public void ParseLayoutItems_SkipsInvalidEntries()
    {
        using var doc = JsonDocument.Parse(
            """
            { "items": [
                { "id": "", "x": 0, "y": 0, "w": 1, "h": 1 },
                { "x": 0, "y": 0, "w": 1, "h": 1 },
                "not-an-object"
            ] }
            """);

        Assert.Empty(BridgeParameters.ParseLayoutItems(doc.RootElement));
    }

    [Fact]
    public void ParseLayoutItems_MissingItems_ReturnsEmpty()
    {
        using var doc = JsonDocument.Parse("{}");

        Assert.Empty(BridgeParameters.ParseLayoutItems(doc.RootElement));
    }
}
