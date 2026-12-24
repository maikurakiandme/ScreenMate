using ScreenMate.Core.Tray;

namespace ScreenMate.Tests;

/// <summary>
/// 托盘提示内容的注册表：发布 / 替换 / 清除 / 快照顺序。
///
/// <para>「一次发布 = 该来源的全量分区」这条语义很关键：provider 没了 / 密钥删了，
/// 上一次的残留必须跟着消失，不能留在托盘里当幽灵数据。</para>
/// </summary>
public class TrayInfoServiceTests
{
    private static TrayInfoSection Section(string source, string id, string title = "标题") =>
        new(source, id, title, new[] { new TrayInfoEntry("5h", 43, "17:14重置") });

    [Fact]
    public void Publish_发布后快照有内容()
    {
        var service = new TrayInfoService();

        service.Publish("token-usage", new[] { Section("token-usage", "minimax") });

        Assert.True(service.HasContent);
        Assert.Single(service.Snapshot());
    }

    [Fact]
    public void Publish_同一来源再发布_旧分区被替换而不是叠加()
    {
        var service = new TrayInfoService();

        service.Publish("token-usage", new[]
        {
            Section("token-usage", "minimax"),
            Section("token-usage", "mimo"),
        });
        service.Publish("token-usage", new[] { Section("token-usage", "minimax") });

        var snapshot = service.Snapshot();
        Assert.Single(snapshot);
        Assert.Equal("minimax", snapshot[0].SectionId);
    }

    [Fact]
    public void Publish_空列表_等于清空该来源()
    {
        var service = new TrayInfoService();
        service.Publish("token-usage", new[] { Section("token-usage", "minimax") });

        service.Publish("token-usage", Array.Empty<TrayInfoSection>());

        Assert.False(service.HasContent);
    }

    [Fact]
    public void Clear_只清掉自己的来源()
    {
        var service = new TrayInfoService();
        service.Publish("a", new[] { Section("a", "x") });
        service.Publish("b", new[] { Section("b", "y") });

        service.Clear("a");

        var snapshot = service.Snapshot();
        Assert.Single(snapshot);
        Assert.Equal("b", snapshot[0].SourceId);
    }

    [Fact]
    public void Snapshot_按来源首次发布顺序排列()
    {
        var service = new TrayInfoService();

        service.Publish("b", new[] { Section("b", "y") });
        service.Publish("a", new[] { Section("a", "x") });

        var snapshot = service.Snapshot();
        Assert.Equal("b", snapshot[0].SourceId);
        Assert.Equal("a", snapshot[1].SourceId);
    }

    [Fact]
    public void Snapshot_来源内部的分区保持发布顺序()
    {
        var service = new TrayInfoService();

        service.Publish("token-usage", new[]
        {
            Section("token-usage", "minimax"),
            Section("token-usage", "mimo"),
        });

        var snapshot = service.Snapshot();
        Assert.Equal("minimax", snapshot[0].SectionId);
        Assert.Equal("mimo", snapshot[1].SectionId);
    }

    [Fact]
    public void Changed_发布与清除都会触发()
    {
        var service = new TrayInfoService();
        var count = 0;
        service.Changed += () => count++;

        service.Publish("a", new[] { Section("a", "x") });
        service.Clear("a");

        Assert.Equal(2, count);
    }

    [Fact]
    public void Clear_清一个不存在的来源_不触发事件()
    {
        var service = new TrayInfoService();
        var count = 0;
        service.Changed += () => count++;

        service.Clear("nope");

        Assert.Equal(0, count);
    }

    [Fact]
    public void Publish_内容没变_不触发事件()
    {
        var service = new TrayInfoService();
        var count = 0;
        service.Changed += () => count++;

        var section = Section("a", "x");
        service.Publish("a", new[] { section });
        service.Publish("a", new[] { Section("a", "x") });

        Assert.Equal(1, count);
    }

    [Fact]
    public void Publish_内容变了_触发事件()
    {
        var service = new TrayInfoService();
        var count = 0;
        service.Changed += () => count++;

        service.Publish("a", new[] { Section("a", "x") });
        service.Publish("a", new[] { Section("a", "x", "新标题") });

        Assert.Equal(2, count);
    }

    [Fact]
    public void Publish_只变了时间进度_也算内容变了()
    {
        // 条形里的时间标记（`|`）靠 elapsedPercent 画 → 它变了必须重排提示。
        var service = new TrayInfoService();
        var count = 0;
        service.Changed += () => count++;

        TrayInfoSection WithElapsed(double elapsed) => new(
            "token-usage",
            "minimax",
            "标题",
            new[] { new TrayInfoEntry("5h", 43, "17:14重置", ElapsedPercent: elapsed) });

        service.Publish("token-usage", new[] { WithElapsed(30) });
        service.Publish("token-usage", new[] { WithElapsed(40) });

        Assert.Equal(2, count);
    }

    [Fact]
    public void 并发发布不会丢数据也不会崩()
    {
        var service = new TrayInfoService();

        Parallel.For(0, 64, i =>
        {
            service.Publish($"p{i}", new[] { Section($"p{i}", "s") });
            _ = service.Snapshot();
        });

        Assert.Equal(64, service.Snapshot().Count);
    }
}
