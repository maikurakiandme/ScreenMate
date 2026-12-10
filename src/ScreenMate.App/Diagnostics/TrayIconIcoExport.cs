using ScreenMate.App.Tray;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 静态托盘图标导出（生成工具，<c>--tray-icon-ico &lt;目录&gt;</c>）：
/// 写出两态的 <c>tray.ico</c>（空闲）/ <c>tray-active.ico</c>（接管）——
/// 这两个文件只是**运行时渲染失败时的回退**（正常路径是
/// <see cref="TrayIconRenderer" /> 按主题 / 强调色实时渲染）。
///
/// <para><b>为什么做成探针而不是另写一套绘制</b>：回退图标与运行时图标必须**同形**，
/// 所以导出直接走 <see cref="TrayIconRenderer.RenderIco" /> ——
/// 同一个渲染器、同一份 <c>Core/Tray/TrayIconShape</c> 几何，只是颜色固定：
/// 空闲 = grey54（中性灰，浅 / 深任务栏都看得清）、接管 = brand80。
/// 脚本入口是 <c>tools/gen-tray-icon.ps1</c>（会先构建再调用这里）。</para>
///
/// <para>在单实例互斥体之前分流，不影响正在运行的实例。</para>
/// </summary>
internal static class TrayIconIcoExport
{
    /// <summary>跑一遍导出。</summary>
    /// <param name="args">命令行（<c>--tray-icon-ico &lt;目录&gt;</c>）。</param>
    /// <param name="log">日志回调（可空）。</param>
    public static void Run(string[] args, Action<string>? log = null)
    {
        var directory = ResolveDirectory(args);
        Directory.CreateDirectory(directory);

        // 颜色取 ThemeRamps（十六进制只允许在 ThemeRamps.cs 里，docs/design/40 §2）。
        var idle = TrayIconRenderer.RenderIco(ThemeRamps.Grey(54));
        var active = TrayIconRenderer.RenderIco(ThemeRamps.Brand(80));
        if (idle is null || active is null)
        {
            Write(log, "[tray-ico] 渲染失败，未写出文件。");
            return;
        }

        var idlePath = Path.Combine(directory, "tray.ico");
        var activePath = Path.Combine(directory, "tray-active.ico");
        File.WriteAllBytes(idlePath, idle);
        File.WriteAllBytes(activePath, active);

        Write(log, $"[tray-ico] 已写出 {idlePath}（{idle.Length} 字节）");
        Write(log, $"[tray-ico] 已写出 {activePath}（{active.Length} 字节）");
    }

    /// <summary>输出目录：命令行给了就用（相对路径按当前目录），默认 <c>assets</c>。</summary>
    private static string ResolveDirectory(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].Equals("--tray-icon-ico", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var next = i + 1 < args.Length ? args[i + 1] : null;
            if (!string.IsNullOrWhiteSpace(next) && !next.StartsWith("--", StringComparison.Ordinal))
            {
                return Path.GetFullPath(next);
            }
        }

        return Path.GetFullPath("assets");
    }

    private static void Write(Action<string>? log, string message)
    {
        Console.WriteLine(message);
        log?.Invoke(message);
    }
}
