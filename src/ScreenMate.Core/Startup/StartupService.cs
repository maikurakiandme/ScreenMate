using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ScreenMate.Core.Startup;

/// <summary>
/// 开机自启：写 HKCU\Software\Microsoft\Windows\CurrentVersion\Run（用户级，不需要管理员权限）。
/// 默认关闭；用户可在设置里勾选。
///
/// <para><b>自启项自带 <c>--silent</c>（静默启动）</b>：开机启动不该闪窗口 / 弹状态气泡。
/// 旧值（没带 <c>--silent</c>）启动时由 <see cref="EnsureSilentFlag" /> 幂等补上，保留原有参数。</para>
/// </summary>
public sealed class StartupService
{
    public const string DefaultRunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    public const string ValueName = "ScreenMate";

    /// <summary>静默启动参数（见 <see cref="CommandLineOptions.Silent" />）。</summary>
    public const string SilentArgument = "--silent";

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

        key.SetValue(ValueName, BuildRunValue(executablePath), RegistryValueKind.String);
    }

    /// <summary>自启项的值：带引号的可执行文件路径 + 静默启动参数。</summary>
    public static string BuildRunValue(string executablePath)
        => $"\"{executablePath}\" {SilentArgument}";

    /// <summary>
    /// 给自启项的值补 <c>--silent</c>（保留原有参数）。
    /// 已带则返回 null（不用写）。
    /// </summary>
    public static string? WithSilentFlag(string value)
    {
        if (Regex.IsMatch(value, @"(^|\s)--silent(\s|$)", RegexOptions.IgnoreCase))
        {
            return null;
        }

        return value.TrimEnd() + " " + SilentArgument;
    }

    /// <summary>启动时把旧自启值补上 <c>--silent</c>（幂等；只在缺时写一次，写失败不影响启动）。</summary>
    public void EnsureSilentFlag(Action<string>? log = null)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: true);
            if (key?.GetValue(ValueName) is not string value || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var updated = WithSilentFlag(value);
            if (updated is null)
            {
                return;
            }

            key.SetValue(ValueName, updated, RegistryValueKind.String);
            log?.Invoke($"开机自启项已补上 {SilentArgument}（静默启动）。");
        }
        catch (Exception ex)
        {
            log?.Invoke($"开机自启项补 {SilentArgument} 失败：{ex.Message}");
        }
    }

    public void Disable()
    {
        using var key = Registry.CurrentUser.OpenSubKey(_runKeyPath, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
