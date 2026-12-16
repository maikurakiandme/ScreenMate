namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 诊断探针的命令行分流：命中某个 <c>--xxx</c> 就自己跑完并返回 true
/// （调用方直接 <c>return</c>，不进 WPF 主程序、不抢单实例互斥体）。
///
/// <para><b>为什么抽出来</b>：这些探针与「组合根」无关，只是入口处的一串早退分支；
/// 每加一个探针就往 <c>App.xaml.cs</c> 里塞一段，组合根行数预算（1600）就是这么被吃掉的。
/// 探针本身各自一个类（<see cref="GdiProbe" /> / <see cref="DisplayProbe" /> / …），这里只管「认参数」。</para>
/// </summary>
internal static class ProbeDispatcher
{
    /// <summary>认参数并跑探针。</summary>
    /// <param name="args">命令行。</param>
    /// <param name="log">日志回调（可空）。</param>
    /// <returns>命中并跑完了某个探针（调用方应直接退出进程）。</returns>
    public static bool TryRun(string[] args, Action<string>? log)
    {
        // 有几个探针的日志回调是**不可空**的形参 → 统一给一个空实现兜底。
        var sink = log ?? (_ => { });

        if (Has(args, "--gdi-probe"))
        {
            if (!GdiProbe.Run(sink))
            {
                // 退出码给 CI / 脚本判结果：有泄漏嫌疑 = 1。
                Environment.ExitCode = 1;
            }

            return true;
        }

        if (Has(args, "--sys-stats-probe"))
        {
            SysStatsProbe.Run(sink);
            return true;
        }

        // 100 卡压测探针（docs/research/10 §6）：起窗口 + WebView2 加载 stress 卡片并采样帧时间。
        if (Has(args, "--perf-probe"))
        {
            PerfProbe.Run(args, sink);
            return true;
        }

        // 内置插件冒烟探针：不接管、不进托盘，验证 Shadow DOM / blob 脚本 / 托管定时器链路。
        if (Has(args, "--plugins-probe"))
        {
            PerfProbe.RunPlugins(sink);
            return true;
        }

        // 插件隔离探针：验证每插件独立 iframe（独立 origin）+ 宿主按消息来源反推 pluginId（docs/research/11 §十一.1）。
        if (Has(args, "--isolation-probe"))
        {
            IsolationProbe.Run(args, sink);
            return true;
        }

        // 插件市场探针：本地假索引跑一遍 检查 → 安装 → 无索引降级（docs/research/11 §十）。
        if (Has(args, "--market-probe"))
        {
            MarketProbe.Run(args, sink);
            return true;
        }

        // 接缝几何探针：只读，不改任何显示配置。
        if (Has(args, "--display-probe"))
        {
            DisplayProbe.Run(args, sink);
            return true;
        }

        // 无接缝布局探针：用 SDC_VALIDATE **只校验不生效**（docs/design/37）。
        // `--seam-apply <秒>` 会临时改显示配置（红线，需用户授权）；`--seam-restore` 还原。
        if (Has(args, "--seam-probe") || Has(args, "--seam-apply") || Has(args, "--seam-restore") || Has(args, "--seam-shift"))
        {
            SeamProbe.Run(args, sink);
            return true;
        }

        if (Has(args, "--cursor-edge-probe"))
        {
            CursorEdgeProbe.Run(sink);
            return true;
        }

        if (Has(args, "--cursor-hide-test"))
        {
            CursorHideTest.Run(sink);
            return true;
        }

        // 托盘图标渲染预览：把两态各尺寸导成 PNG + 对照图，不依赖任务栏就能目检。
        if (Has(args, "--tray-icon-preview"))
        {
            TrayIconPreview.Run(args, sink);
            return true;
        }

        // 静态托盘图标导出（生成工具）：回退用的 tray*.ico，与运行时同一条渲染路径。
        if (Has(args, "--tray-icon-ico"))
        {
            TrayIconIcoExport.Run(args, sink);
            return true;
        }

        // 托盘菜单渲染探针：自己弹一次菜单（不受单实例互斥体影响）。
        if (Has(args, "--tray-menu-probe"))
        {
            TrayMenuProbe.Run(args, sink);
            return true;
        }

        return false;
    }

    private static bool Has(string[] args, string name)
        => args.Any(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
}
