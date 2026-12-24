using System.Text.Json;
using ScreenMate.Core.Tray;

namespace ScreenMate.Tests;

/// <summary>
/// 插件通过 <c>tray.publish</c> 提交内容的解析与硬校验。
///
/// <para>插件是不可信输入源（docs/research/00 R8）：分区数、条目数、文本长度、颜色格式
/// 全部由宿主兜底 —— 超限截断，格式错整条拒绝。</para>
/// </summary>
public class TrayInfoParserTests
{
    private static JsonElement Payload(string json) => JsonDocument.Parse(json).RootElement;

    private const string Valid = """
    {
      "sections": [
        {
          "id": "minimax",
          "title": "MiniMax",
          "icon": "📈",
          "accent": "#FF6452",
          "accentTo": "#9A0010",
          "entries": [
            { "label": "5h", "percent": 43, "text": "17:14重置" },
            { "label": "周", "percent": 92, "text": "11-30重置", "low": true }
          ]
        }
      ]
    }
    """;

    [Fact]
    public void 正常内容_解析成分区()
    {
        var ok = TrayInfoParser.TryParse(Payload(Valid), "token-usage", out var sections, out var error);

        Assert.True(ok);
        Assert.Null(error);
        var section = Assert.Single(sections);
        Assert.Equal("token-usage", section.SourceId);
        Assert.Equal("minimax", section.SectionId);
        Assert.Equal("MiniMax", section.Title);
        Assert.Equal("📈", section.Icon);
        Assert.Equal("#FF6452", section.Accent);
        Assert.Equal("#9A0010", section.AccentTo);
        Assert.Equal(2, section.Entries.Count);
        Assert.Equal(43, section.Entries[0].Percent);
        Assert.Equal("17:14重置", section.Entries[0].Text);
        Assert.True(section.Entries[1].Low);
    }

    [Fact]
    public void 来源来自宿主_不取payload()
    {
        var payload = Payload("""
        { "pluginId": "伪造的", "sections": [ { "id": "x", "title": "X", "entries": [ { "label": "a" } ] } ] }
        """);

        var ok = TrayInfoParser.TryParse(payload, "真实插件", out var sections, out _);

        Assert.True(ok);
        Assert.Equal("真实插件", Assert.Single(sections).SourceId);
    }

    [Fact]
    public void 没有sections_拒绝()
    {
        var ok = TrayInfoParser.TryParse(Payload("{}"), "p", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void sections为空数组_拒绝()
    {
        var ok = TrayInfoParser.TryParse(Payload("""{ "sections": [] }"""), "p", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void 分区缺少id_拒绝()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""{ "sections": [ { "title": "X", "entries": [ { "label": "a" } ] } ] }"""),
            "p", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void 分区id重复_拒绝()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""
            { "sections": [
              { "id": "x", "title": "X", "entries": [ { "label": "a" } ] },
              { "id": "x", "title": "Y", "entries": [ { "label": "b" } ] }
            ] }
            """),
            "p", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void 分区没有条目_拒绝()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""{ "sections": [ { "id": "x", "title": "X", "entries": [] } ] }"""),
            "p", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void 分区数超限_拒绝()
    {
        var sections = string.Join(",", Enumerable.Range(0, TrayInfoParser.MaxSections + 1)
            .Select(i => $$"""{ "id": "s{{i}}", "title": "T", "entries": [ { "label": "a" } ] }"""));

        var ok = TrayInfoParser.TryParse(Payload($$"""{ "sections": [{{sections}}] }"""), "p", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void 条目数超限_拒绝()
    {
        var entries = string.Join(",", Enumerable.Range(0, TrayInfoParser.MaxEntriesPerSection + 1)
            .Select(i => $$"""{ "label": "l{{i}}" }"""));

        var ok = TrayInfoParser.TryParse(
            Payload($$"""{ "sections": [ { "id": "x", "title": "T", "entries": [{{entries}}] } ] }"""),
            "p", out _, out var error);

        Assert.False(ok);
        Assert.NotNull(error);
    }

    [Fact]
    public void 百分比超范围_钳到0到100()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""
            { "sections": [ { "id": "x", "title": "T", "entries": [ { "label": "a", "percent": 180 }, { "label": "b", "percent": -5 } ] } ] }
            """),
            "p", out var sections, out _);

        Assert.True(ok);
        Assert.Equal(100, sections[0].Entries[0].Percent);
        Assert.Equal(0, sections[0].Entries[1].Percent);
    }

    [Fact]
    public void 时间进度可选_越界钳到0到100_不传就是没有()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""
            { "sections": [ { "id": "x", "title": "T", "entries": [
              { "label": "a", "percent": 43, "elapsedPercent": 37 },
              { "label": "b", "percent": 43, "elapsedPercent": 180 },
              { "label": "c", "percent": 43, "elapsedPercent": -5 },
              { "label": "d", "percent": 43 }
            ] } ] }
            """),
            "p", out var sections, out _);

        Assert.True(ok);
        var entries = sections[0].Entries;
        Assert.Equal(37, entries[0].ElapsedPercent);
        Assert.True(entries[0].HasTimeMarker);
        Assert.Equal(100, entries[1].ElapsedPercent);
        Assert.Equal(0, entries[2].ElapsedPercent);
        Assert.Null(entries[3].ElapsedPercent);
        Assert.False(entries[3].HasTimeMarker);
    }

    [Fact]
    public void 文本超长_截断()
    {
        var longText = new string('x', TrayInfoParser.MaxTextLength + 50);

        var ok = TrayInfoParser.TryParse(
            Payload($$"""{ "sections": [ { "id": "x", "title": "T", "entries": [ { "label": "a", "text": "{{longText}}" } ] } ] }"""),
            "p", out var sections, out _);

        Assert.True(ok);
        Assert.Equal(TrayInfoParser.MaxTextLength, sections[0].Entries[0].Text!.Length);
    }

    [Fact]
    public void 颜色格式不对_当没有品牌色_不拒绝整条()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""{ "sections": [ { "id": "x", "title": "T", "accent": "红色", "entries": [ { "label": "a" } ] } ] }"""),
            "p", out var sections, out _);

        Assert.True(ok);
        Assert.Null(sections[0].Accent);
    }

    [Fact]
    public void 纯文本条目_没有百分比也能发布()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""{ "sections": [ { "id": "w", "title": "天气", "entries": [ { "label": "北京", "text": "26° 多云" } ] } ] }"""),
            "p", out var sections, out _);

        Assert.True(ok);
        var entry = sections[0].Entries[0];
        Assert.Null(entry.Percent);
        Assert.False(entry.HasBar);
        Assert.Equal("26° 多云", entry.Text);
    }

    [Fact]
    public void 空标签_占位破折号()
    {
        var ok = TrayInfoParser.TryParse(
            Payload("""{ "sections": [ { "id": "x", "title": "T", "entries": [ { "label": "" } ] } ] }"""),
            "p", out var sections, out _);

        Assert.True(ok);
        Assert.Equal(TrayInfoEntry.EmptyLabel, sections[0].Entries[0].SafeLabel);
    }
}
