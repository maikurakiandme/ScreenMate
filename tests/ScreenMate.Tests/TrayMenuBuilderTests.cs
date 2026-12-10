using System.Text.Json;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;

namespace ScreenMate.Tests;

/// <summary>
/// 托盘菜单内容（<see cref="TrayMenuBuilder" />）：结构、勾选态、可选项，以及
/// **图标码位必须渲染验证过**（豆腐块只有肉眼能发现，docs/design/40 §4）。
/// </summary>
public sealed class TrayMenuBuilderTests
{
    private static TrayMenuState State(
        bool takeover = false,
        IReadOnlyList<Scene>? scenes = null,
        string activeSceneId = "",
        IReadOnlyList<DisplayInfo>? displays = null,
        string selectedDisplayId = "",
        bool simulation = false,
        bool layoutEdit = true,
        bool import = true,
        bool openLog = true)
        => new(
            takeover,
            scenes ?? Array.Empty<Scene>(),
            activeSceneId,
            displays ?? Array.Empty<DisplayInfo>(),
            selectedDisplayId,
            simulation,
            layoutEdit,
            import,
            openLog);

    private static Scene MakeScene(string id, string name)
        => new() { Id = id, Name = name };

    private static DisplayInfo MakeDisplay(string id)
        => new(id, id, new ScreenRect(0, 0, 1920, 1080), IsPrimary: false);

    [Fact]
    public void MenuStartsWithTakeoverAndEndsWithExit()
    {
        var items = TrayMenuBuilder.Build(State());

        Assert.Equal("takeover", items[0].Id);
        Assert.Equal(TrayMenuItemKind.Toggle, items[0].Kind);
        Assert.Equal("exit", items[^1].Id);
        Assert.Equal(TrayMenuItemKind.Command, items[^1].Kind);
    }

    [Fact]
    public void TakeoverTextAndCheckFollowState()
    {
        var off = TrayMenuBuilder.Build(State(takeover: false))[0];
        var on = TrayMenuBuilder.Build(State(takeover: true))[0];

        Assert.Contains("副屏专用", off.Text, StringComparison.Ordinal);
        Assert.False(off.IsChecked);
        Assert.Contains("已启用", on.Text, StringComparison.Ordinal);
        Assert.True(on.IsChecked);
    }

    [Fact]
    public void OptionalItemsDisappearWhenTheHostDoesNotProvideThem()
    {
        var items = TrayMenuBuilder.Build(State(layoutEdit: false, import: false, openLog: false));
        var ids = items.Select(i => i.Id).ToList();

        Assert.DoesNotContain("layout-edit", ids);
        Assert.DoesNotContain("import-plugin", ids);
        Assert.DoesNotContain("open-log", ids);
        Assert.Contains("reload", ids);
        Assert.Contains("settings", ids);
    }

    [Fact]
    public void ScenesSubmenuOnlyAppearsWhenThereAreScenesAndChecksTheActiveOne()
    {
        var none = TrayMenuBuilder.Build(State());
        Assert.DoesNotContain(none, i => i.Id == "scenes");

        var scenes = new[] { MakeScene("a", "日常"), MakeScene("b", "演示") };
        var items = TrayMenuBuilder.Build(State(scenes: scenes, activeSceneId: "b"));
        var submenu = Assert.Single(items, i => i.Id == "scenes");

        Assert.Equal(TrayMenuItemKind.Submenu, submenu.Kind);
        Assert.NotNull(submenu.Children);
        Assert.Equal(2, submenu.Children!.Count);
        Assert.Equal("scene:a", submenu.Children[0].Id);
        Assert.False(submenu.Children[0].IsChecked);
        Assert.Equal("scene:b", submenu.Children[1].Id);
        Assert.True(submenu.Children[1].IsChecked);
    }

    [Fact]
    public void DisplaySubmenuOnlyAppearsWithMoreThanOneScreen()
    {
        var single = TrayMenuBuilder.Build(State(displays: new[] { MakeDisplay("only") }));
        Assert.DoesNotContain(single, i => i.Id == "displays");

        var multi = TrayMenuBuilder.Build(State(
            displays: new[] { MakeDisplay("one"), MakeDisplay("two") },
            selectedDisplayId: "two"));
        var submenu = Assert.Single(multi, i => i.Id == "displays");

        Assert.NotNull(submenu.Children);
        Assert.True(submenu.Children![1].IsChecked);
        Assert.Equal("display:two", submenu.Children[1].Id);
    }

    [Fact]
    public void SeparatorsAreOnlySeparators()
    {
        var items = TrayMenuBuilder.Build(State());

        foreach (var separator in items.Where(i => i.Kind == TrayMenuItemKind.Separator))
        {
            Assert.Equal("separator", separator.Id);
            Assert.Equal(string.Empty, separator.Text);
            Assert.Null(separator.Children);
        }
    }

    [Fact]
    public void EveryGlyphIsInTheRenderedVerifiedList()
    {
        // 回归防线：菜单图标加码位时必须先渲染成图片肉眼确认，再登记到 tools/design/icon-glyphs.json。
        var verified = LoadVerifiedGlyphs();

        foreach (var glyph in TrayMenuGlyphs.All)
        {
            var code = ((int)glyph[0]).ToString("X4");
            Assert.True(verified.Contains(code), $"托盘菜单字形 {code} 不在已渲染验证清单里");
        }
    }

    [Fact]
    public void MenuOnlyUsesGlyphsFromTheSharedList()
    {
        // 菜单里出现的字形必须来自 TrayMenuGlyphs（否则绕过了上面那条校验）。
        var known = TrayMenuGlyphs.All.ToHashSet(StringComparer.Ordinal);

        void Walk(IReadOnlyList<TrayMenuItem> items)
        {
            foreach (var item in items)
            {
                if (item.Glyph is not null)
                {
                    Assert.Contains(item.Glyph, known);
                }

                if (item.Children is { } children)
                {
                    Walk(children);
                }
            }
        }

        Walk(TrayMenuBuilder.Build(State(
            scenes: new[] { MakeScene("a", "日常") },
            displays: new[] { MakeDisplay("one"), MakeDisplay("two") })));
    }

    private static HashSet<string> LoadVerifiedGlyphs()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ScreenMate.slnx")))
        {
            dir = dir.Parent;
        }

        Assert.NotNull(dir);

        var path = Path.Combine(dir!.FullName, "tools", "design", "icon-glyphs.json");
        Assert.True(File.Exists(path), $"找不到 {path}");

        using var document = JsonDocument.Parse(File.ReadAllText(path));
        var verified = document.RootElement.GetProperty("verified");

        return verified.EnumerateArray()
            .Select(e => e.GetString()!.ToUpperInvariant())
            .ToHashSet(StringComparer.Ordinal);
    }
}
