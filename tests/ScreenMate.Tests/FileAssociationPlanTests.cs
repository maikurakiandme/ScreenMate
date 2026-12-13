using ScreenMate.Core.Startup;

namespace ScreenMate.Tests;

/// <summary>
/// <see cref="FileAssociationPlan" />：插件专有格式 <c>.ScreenMate</c> 的注册表计划。
/// 命令行带空格路径必须引号包裹（真机程序目录常见 <c>Program Files</c>）。
/// </summary>
public class FileAssociationPlanTests
{
    [Fact]
    public void Build_WiresExtensionToProgIdAndIconToExecutable()
    {
        var entries = FileAssociationPlan.Build(@"C:\Apps\ScreenMate\ScreenMate.App.exe");

        Assert.Equal(".ScreenMate", entries[0].KeyPath);
        Assert.Equal("ScreenMate.Plugin", entries[0].Value);
        Assert.Equal("ScreenMate.Plugin", entries[1].KeyPath);

        var icon = entries.Single(e => e.KeyPath.EndsWith("DefaultIcon", StringComparison.Ordinal));
        Assert.Equal("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\",0", icon.Value);

        var command = entries.Single(e => e.KeyPath.EndsWith("command", StringComparison.Ordinal));
        Assert.Equal(
            "\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --install-plugin \"%1\"",
            command.Value);
    }

    [Fact]
    public void Build_KeepsQuotesWhenPathContainsSpaces()
    {
        var entries = FileAssociationPlan.Build(@"C:\Program Files\ScreenMate\ScreenMate.App.exe");

        var command = entries.Single(e => e.KeyPath.EndsWith("command", StringComparison.Ordinal));
        Assert.StartsWith("\"C:\\Program Files\\ScreenMate\\ScreenMate.App.exe\"", command.Value);
    }

    [Fact]
    public void Build_RejectsEmptyPath()
    {
        Assert.ThrowsAny<ArgumentException>(() => FileAssociationPlan.Build(" "));
    }
}
