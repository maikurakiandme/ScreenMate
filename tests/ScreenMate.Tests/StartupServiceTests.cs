using Microsoft.Win32;
using ScreenMate.Core.Startup;

namespace ScreenMate.Tests;

/// <summary>
/// 开机自启（注册表）。
/// 为不碰真实的 Run 键，测试用独立子键，结束后删除。
/// </summary>
public class StartupServiceTests : IDisposable
{
    private const string TestKeyPath = @"Software\ScreenMateTests\Run";

    public void Dispose()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\ScreenMateTests", writable: true);
            if (key is not null)
            {
                if (key.GetSubKeyNames().Contains("Run"))
                {
                    key.DeleteSubKey("Run", throwOnMissingSubKey: false);
                }

                if (key.GetValueNames().Length > 0)
                {
                    key.DeleteValue(string.Empty, throwOnMissingValue: false);
                }
            }
        }
        catch (Exception)
        {
        }
    }

    [Fact]
    public void Enable_ThenDisable_TogglesState()
    {
        var service = new StartupService(TestKeyPath);
        service.Disable();

        Assert.False(service.IsEnabled());

        service.Enable(@"C:\Apps\ScreenMate\ScreenMate.App.exe");
        Assert.True(service.IsEnabled());

        service.Disable();
        Assert.False(service.IsEnabled());
    }

    [Fact]
    public void Enable_StoresQuotedPathWithSilentArgument()
    {
        var service = new StartupService(TestKeyPath);
        service.Disable();

        service.Enable(@"C:\Apps\ScreenMate\ScreenMate.App.exe");

        using var key = Registry.CurrentUser.OpenSubKey(TestKeyPath, writable: false);
        var value = key?.GetValue(StartupService.ValueName) as string;
        Assert.Equal("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --silent", value);
    }

    [Fact]
    public void BuildRunValue_QuotesPathAndAddsSilent()
    {
        Assert.Equal(
            "\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --silent",
            StartupService.BuildRunValue(@"C:\Apps\ScreenMate\ScreenMate.App.exe"));
    }

    [Theory]
    [InlineData("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\"", "\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --silent")]
    [InlineData("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --takeover", "\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --takeover --silent")]
    [InlineData("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --silent", null)]
    [InlineData("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --Silent --takeover", null)]
    [InlineData("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --silently", "\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --silently --silent")]
    public void WithSilentFlag_AppendsOnlyWhenMissing(string value, string? expected)
    {
        Assert.Equal(expected, StartupService.WithSilentFlag(value));
    }

    [Fact]
    public void EnsureSilentFlag_MigratesOldValueAndIsIdempotent()
    {
        var service = new StartupService(TestKeyPath);
        service.Disable();

        // 旧版本写的值（没有 --silent）。
        using (var key = Registry.CurrentUser.CreateSubKey(TestKeyPath, writable: true))
        {
            key.SetValue(
                StartupService.ValueName,
                "\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --takeover",
                RegistryValueKind.String);
        }

        service.EnsureSilentFlag();

        string? Read() => Registry.CurrentUser.OpenSubKey(TestKeyPath, writable: false)
            ?.GetValue(StartupService.ValueName) as string;

        Assert.Equal("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --takeover --silent", Read());

        // 幂等：再跑一次不改值。
        service.EnsureSilentFlag();
        Assert.Equal("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\" --takeover --silent", Read());
    }
}
