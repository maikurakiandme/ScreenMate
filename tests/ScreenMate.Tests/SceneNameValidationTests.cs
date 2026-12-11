using ScreenMate.Core.Settings;

namespace ScreenMate.Tests;

/// <summary>
/// 场景名校验 + 定时时间解析（从 WPF 页面下沉到 Core 的纯逻辑）。
/// </summary>
public class SceneNameValidationTests
{
    private static Scene NewScene(string name) => new() { Name = name };

    [Fact]
    public void ValidateName_空名_判为空()
    {
        var result = Scene.ValidateName("   ", Array.Empty<Scene>(), null, out var error);

        Assert.Equal(Scene.SceneNameValidation.Empty, result);
        Assert.NotNull(error);
    }

    [Fact]
    public void ValidateName_null_判为空()
    {
        var result = Scene.ValidateName(null, Array.Empty<Scene>(), null, out var error);

        Assert.Equal(Scene.SceneNameValidation.Empty, result);
        Assert.NotNull(error);
    }

    [Fact]
    public void ValidateName_合法名_通过()
    {
        var result = Scene.ValidateName("工作", new[] { NewScene("休息") }, null, out var error);

        Assert.Equal(Scene.SceneNameValidation.Ok, result);
        Assert.Null(error);
    }

    [Fact]
    public void ValidateName_与其它场景同名_判为重名()
    {
        var result = Scene.ValidateName("工作", new[] { NewScene("工作") }, null, out var error);

        Assert.Equal(Scene.SceneNameValidation.Duplicate, result);
        Assert.Contains("工作", error);
    }

    [Fact]
    public void ValidateName_与其它场景同名但大小写不同_仍判为重名()
    {
        var result = Scene.ValidateName("WORK", new[] { NewScene("work") }, null, out _);

        Assert.Equal(Scene.SceneNameValidation.Duplicate, result);
    }

    [Fact]
    public void ValidateName_重命名成自己的名字_允许()
    {
        var self = NewScene("工作");

        var result = Scene.ValidateName("工作", new[] { self }, self, out _);

        Assert.Equal(Scene.SceneNameValidation.Ok, result);
    }

    [Fact]
    public void ValidateName_重命名成别的场景同名_判为重名()
    {
        var self = NewScene("工作");
        var other = NewScene("休息");

        var result = Scene.ValidateName("休息", new[] { self, other }, self, out _);

        Assert.Equal(Scene.SceneNameValidation.Duplicate, result);
    }
}
