using Microsoft.Win32;
using ScreenMate.Core.Startup;

namespace ScreenMate.Core.Tests;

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
    public void Enable_StoresQuotedExecutablePath()
    {
        var service = new StartupService(TestKeyPath);
        service.Disable();

        service.Enable(@"C:\Apps\ScreenMate\ScreenMate.App.exe");

        using var key = Registry.CurrentUser.OpenSubKey(TestKeyPath, writable: false);
        var value = key?.GetValue(StartupService.ValueName) as string;
        Assert.Equal("\"C:\\Apps\\ScreenMate\\ScreenMate.App.exe\"", value);
    }
}
