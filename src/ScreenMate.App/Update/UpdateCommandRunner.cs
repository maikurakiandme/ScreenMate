using System;
using System.Threading.Tasks;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Update;

namespace ScreenMate.App.Update;

/// <summary>
/// 命令行自更新（<c>--update-now</c>，2026-12-13 从组合根抽出）：
/// 跑一遍完整更新流程（检查 → 下载 → 应用并重启），全程写日志。
/// 与 <c>--update-source &lt;路径或URL&gt;</c> 配合使用，可以对着本地目录验证整条更新链路。
/// </summary>
/// <remarks>
/// <para><b>跑完必须退出进程</b>。这个模式没有托盘图标，如果它活着就一直占着单实例互斥体，
/// 之后用户点图标启动 → 新实例发现已有实例 → 直接退出 → 表现为「点击后无反应」。
/// 真机事故：2026-11-28 更新测试用 <c>--update-now</c> 后网络失败，进程没退，
/// 本机 ScreenMate 从此点不开。</para>
/// </remarks>
public static class UpdateCommandRunner
{
    /// <param name="service">更新服务（已配置好更新源）。</param>
    /// <param name="log">日志。</param>
    /// <param name="beforeExit">退出前的清理（组合根的 PrepareForExit；更新走进程直接退出，不经过 OnExit）。</param>
    public static async Task RunAsync(VelopackUpdateService service, IAppLog? log, Action beforeExit)
    {
        var exitCode = 0;
        try
        {
            var check = await service.CheckAsync();
            log?.Info($"[自更新] 检查：{check.Stage} / {check.Message}");
            if (check.Stage != UpdateStage.UpdateAvailable)
            {
                exitCode = check.Stage == UpdateStage.Failed ? 1 : 0;
                return;
            }

            var progress = new Progress<int>(percent => log?.Info($"[自更新] 下载进度 {percent}%"));
            var download = await service.DownloadAsync(progress);
            log?.Info($"[自更新] 下载：{download.Stage} / {download.Message}");
            if (download.Stage != UpdateStage.ReadyToInstall)
            {
                exitCode = 1;
                return;
            }

            log?.Info("[自更新] 应用更新并重启。");
            service.ApplyAndRestart();
        }
        catch (Exception ex)
        {
            log?.Error("[自更新] 失败", ex);
            exitCode = 1;
        }
        finally
        {
            log?.Info("[自更新] 命令行模式结束，退出进程（释放单实例互斥体）。");
            try
            {
                beforeExit();
            }
            catch (Exception ex)
            {
                log?.Warn($"[自更新] 退出前清理失败：{ex.Message}");
            }

            Environment.Exit(exitCode);
        }
    }
}
