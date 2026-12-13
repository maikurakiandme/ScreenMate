using System.IO;
using System.Threading;
using System.Windows;
using Microsoft.Win32;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Startup;
using ScreenMate.Plugins;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 插件包安装的接线层协调器：文件对话框导入、双击 <c>.ScreenMate</c> 文件（转交 / 随启动安装）。
///
/// <para><b>转交设计（单写者）</b>：双击 <c>.ScreenMate</c> 会用 <c>--install-plugin &lt;包&gt;</c>
/// 唤起一个新实例。已有实例在跑时，新实例<b>不自己装</b>（两个进程并发写 user-plugins 会互相踩），
/// 而是把包路径写进约定文件 + 发命名事件，由主实例安装并用托盘提示结果。</para>
///
/// <para>从组合根抽出来（架构预算门禁）；组合根只负责给依赖。</para>
/// </summary>
public sealed class PluginInstallCoordinator
{
    /// <summary>插件安装请求事件（双击 .ScreenMate 文件时新实例转交给主实例）。</summary>
    public const string InstallRequestEventName = @"Local\ScreenMate.PluginInstallRequest";

    private readonly Func<PluginService?> _pluginService;
    private readonly Action<string> _notify;
    private readonly Action<string>? _log;
    private readonly IAppLog? _appLog;
    private readonly AppPaths _paths;
    private EventWaitHandle? _installEvent;

    /// <param name="paths">应用路径（待装包转交文件在 AppDataRoot 下）。</param>
    /// <param name="pluginService">插件服务（组合根建好之前可能为 null）。</param>
    /// <param name="notify">托盘提示。</param>
    /// <param name="log">日志。</param>
    /// <param name="appLog">异常日志（可空）。</param>
    public PluginInstallCoordinator(
        AppPaths paths,
        Func<PluginService?> pluginService,
        Action<string> notify,
        Action<string>? log = null,
        IAppLog? appLog = null)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
        _pluginService = pluginService ?? throw new ArgumentNullException(nameof(pluginService));
        _notify = notify;
        _log = log;
        _appLog = appLog;
    }

    /// <summary>第二个实例：把待装插件包路径转交给主实例（写入约定文件 + 发事件）。</summary>
    public static void Forward(string packagePath, AppPaths paths)
    {
        try
        {
            File.WriteAllText(paths.PendingPluginInstallFile, packagePath);
            if (EventWaitHandle.TryOpenExisting(InstallRequestEventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch (Exception)
        {
            // 转交失败：主实例没收到，用户可以在设置里手动导入。
        }
    }

    /// <summary>主实例：启动「装插件」请求的事件监听（后台线程，收到就切 UI 线程安装）。</summary>
    public void StartListener(Action<Action> marshalToUi)
    {
        try
        {
            var installEvent = new EventWaitHandle(false, EventResetMode.AutoReset, InstallRequestEventName);
            _installEvent = installEvent;
            var thread = new Thread(() =>
            {
                while (installEvent is not null)
                {
                    try
                    {
                        if (!installEvent.WaitOne(TimeSpan.FromSeconds(1)))
                        {
                            continue;
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }

                    marshalToUi(InstallPending);
                }
            })
            {
                IsBackground = true,
                Name = "ScreenMate.PluginInstall",
            };
            thread.Start();
        }
        catch (Exception ex)
        {
            _appLog?.Error("插件安装请求监听启动失败（不影响主功能）。", ex);
        }
    }

    /// <summary>停止监听（退出时调）。</summary>
    public void Dispose() => _installEvent?.Dispose();

    /// <summary>安装转交过来 / 命令行指定的插件包（UI 线程）。</summary>
    public void InstallPending()
    {
        string? packagePath = null;
        try
        {
            if (File.Exists(_paths.PendingPluginInstallFile))
            {
                packagePath = File.ReadAllText(_paths.PendingPluginInstallFile).Trim();
                File.Delete(_paths.PendingPluginInstallFile);
            }
        }
        catch (Exception ex)
        {
            _appLog?.Error("读取待装插件路径失败。", ex);
        }

        if (string.IsNullOrWhiteSpace(packagePath))
        {
            return;
        }

        InstallPackage(packagePath);
    }

    /// <summary>装一个插件包（.ScreenMate / zip 都行：容器都是 zip），结果走托盘提示。</summary>
    public void InstallPackage(string packagePath)
    {
        var service = _pluginService();
        if (service is null)
        {
            return;
        }

        try
        {
            var result = service.ImportZip(packagePath);
            _notify(result.Success ? result.Message : $"导入失败：{result.Message}");
        }
        catch (Exception ex)
        {
            _appLog?.Error("安装插件包失败。", ex);
            _notify($"导入失败：{ex.Message}");
        }
    }

    /// <summary>托盘「导入插件」：文件对话框选包安装（异常绝不逃出托盘回调）。</summary>
    public void ImportFromDialog()
    {
        try
        {
            var dialog = new OpenFileDialog
            {
                Title = "导入插件（ScreenMate 插件包）",
                Filter = "ScreenMate 插件包|*.ScreenMate;*.zip|所有文件|*.*",
                CheckFileExists = true,
            };

            if (dialog.ShowDialog() != true)
            {
                return;
            }

            InstallPackage(dialog.FileName);
        }
        catch (Exception ex)
        {
            // 文件对话框本身也可能失败（磁盘 / 权限）—— 不能让异常从托盘回调里逃出去。
            _appLog?.Error("导入插件失败。", ex);
            _notify($"导入失败：{ex.Message}");
        }
    }
}
