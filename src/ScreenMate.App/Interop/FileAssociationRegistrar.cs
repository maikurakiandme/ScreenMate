using System.Runtime.InteropServices;
using Microsoft.Win32;
using ScreenMate.Core.Startup;

namespace ScreenMate.App.Interop;

/// <summary>
/// 文件关联注册的执行层：<see cref="FileAssociationPlan" /> 算出的项写进
/// <c>HKCU\Software\Classes</c>（当前用户、无需管理员；2026-12-12 用户确认「启动时自动注册」）。
///
/// <para>幂等：每次启动重写一遍（升级换了安装路径后关联自动跟上）。
/// 写失败只记日志不抛 —— 文件关联是便利功能，不能拖垮启动。</para>
/// </summary>
internal static class FileAssociationRegistrar
{
    private const string ClassesRoot = @"Software\Classes";

    /// <summary>注册（幂等）。返回是否全部成功。</summary>
    /// <param name="executablePath">ScreenMate.App.exe 完整路径。</param>
    /// <param name="log">日志回调（可空）。</param>
    public static bool Register(string executablePath, Action<string>? log = null)
    {
        try
        {
            foreach (var entry in FileAssociationPlan.Build(executablePath))
            {
                using var key = Registry.CurrentUser.CreateSubKey($@"{ClassesRoot}\{entry.KeyPath}");
                key?.SetValue(string.Empty, entry.Value);
            }

            // 通知资源管理器刷新关联（图标 / 打开方式才会立刻更新）。
            SHChangeNotify(SHCNE_ASSOCCHANGED, SHCNF_IDLIST, IntPtr.Zero, IntPtr.Zero);
            log?.Invoke($"文件关联已注册：{FileAssociationPlan.Extension} → {executablePath}");
            return true;
        }
        catch (Exception ex)
        {
            log?.Invoke($"文件关联注册失败（不影响主功能）：{ex.Message}");
            return false;
        }
    }

    private const uint SHCNE_ASSOCCHANGED = 0x08000000;
    private const uint SHCNF_IDLIST = 0;

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint wEventId, uint uFlags, IntPtr dwItem1, IntPtr dwItem2);
}
