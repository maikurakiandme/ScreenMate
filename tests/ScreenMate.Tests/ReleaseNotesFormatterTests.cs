using ScreenMate.Core.Update;

namespace ScreenMate.Tests;

/// <summary>
/// 更新说明显示前清洗（<see cref="ReleaseNotesFormatter" />）：
/// CHANGELOG 是 Markdown 原文，「关于」页是纯文本展示 —— 标记要清掉、结构要留住。
/// </summary>
public sealed class ReleaseNotesFormatterTests
{
    [Fact]
    public void 去掉标题记号与粗体与行内代码()
    {
        var text = ReleaseNotesFormatter.Normalize("## v1.2.0 — 今天\n\n**把菜单瘦身了**，入口在 `设置` 里。");

        Assert.Equal("v1.2.0 — 今天\n\n把菜单瘦身了，入口在 设置 里。", text);
    }

    [Fact]
    public void 链接只留文字()
    {
        var text = ReleaseNotesFormatter.Normalize("发版流程见 [docs/design/30](docs/design/30-release-process.md)。");

        Assert.Equal("发版流程见 docs/design/30。", text);
    }

    [Fact]
    public void 引用行去行首符号_分隔线变横线()
    {
        var text = ReleaseNotesFormatter.Normalize("> 本文件记录**已发布版本**。\n>\n> 只有大功能才动第二位。\n\n---\n\n正文");

        Assert.Equal("本文件记录已发布版本。\n\n只有大功能才动第二位。\n\n──────────\n\n正文", text);
    }

    [Fact]
    public void 空输入返回空串_不抛异常()
    {
        Assert.Equal(string.Empty, ReleaseNotesFormatter.Normalize(null));
        Assert.Equal(string.Empty, ReleaseNotesFormatter.Normalize(string.Empty));

        // 不成对的标记（用户手改坏）也不抛异常。
        var text = ReleaseNotesFormatter.Normalize("**没有收尾的粗体 [没有收尾的链接");
        Assert.Contains("没有收尾的粗体", text);
    }
}
