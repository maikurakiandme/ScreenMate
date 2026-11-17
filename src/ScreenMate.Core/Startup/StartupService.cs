using Microsoft.Win32;

namespace ScreenMate.Core.Startup;

/// <summary>
/// 开机自启：写 HKCU\Software\Microsoft\Windows\CurrentVersion\Run（用户级，不需要管理员权限）。
/// 默认关闭；用户可在设置里勾选。
/// </summary>
public sealed class StartupService
{
    public const string DefaultRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "ScreenMate";

    private readonly string _runKeyPath;

    public StartupService(string? runKeyPath = null)
    {
        _runKeyPath = runKeyPath ?? DefaultRunKeyPath;
    }

    public bool IsEnabled()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: false);
            return key?.GetValue(ValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Enable(string executablePath)
    {
        using var key = Registry.CurrentUser.CreateSubKey(_runKeyPath, writable: true)
            ?? throw new InvalidOperationException("无法打开启动项注册表键。");

        key.SetValue(ValueName, $"\"{executablePath}\"", RegistryValueKind.String);
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
