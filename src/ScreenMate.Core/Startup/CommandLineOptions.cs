namespace ScreenMate.Core.Startup;

/// <summary>
/// 命令行参数（解析成不可变对象，纯逻辑 → 可单测）。
///
/// <para>用法（AGENTS.md「验证」一节）：
/// <c>--takeover</c> 启动即接管、<c>--settings</c> 启动即开设置、
/// <c>--dev-sim [n]</c> 模拟 n 块副屏、<c>--dev-preview</c> 只显示仪表盘预览、
/// <c>--tray-preview</c> 把最终托盘提示文字打到日志（排版调试用，旧名 <c>--usage-preview</c> 仍可用）、
/// <c>--edit-layout</c> 启动后进入布局编辑、<c>--scene &lt;名称或id&gt;</c> 按场景拉起、
/// <c>--update-now</c> 跑一遍完整更新流程、<c>--update-source &lt;路径或URL&gt;</c> 指定更新源、
/// <c>--market-source &lt;目录或URL&gt;</c> 指定插件市场源（本地假索引 / 镜像）、
/// <c>--install-plugin &lt;包路径&gt;</c> 安装插件包（<c>.ScreenMate</c> 文件关联的双击入口）、
/// <c>--silent</c> 静默启动（开机自启用：<c>StartupService</c> 写自启项时自动带上）、
/// <c>--diagnostics</c> 打开诊断模式（页面自检、数据桥自检、DevTools）。</para>
/// </summary>
public sealed class CommandLineOptions
{
    /// <summary>命令行跑「检查 → 下载 → 应用更新」全流程（跑完必须退出进程）。</summary>
    public bool UpdateNow { get; init; }

    /// <summary>自定义更新源（本地目录 / 自建源 URL）；为空表示用 GitHub Releases。</summary>
    public string? UpdateSource { get; init; }

    /// <summary>
    /// 自定义插件市场源：本地目录（自备假索引/镜像）或 URL；为空表示用内置的 ScreenMate-Plugins 索引。
    /// 本地目录就是该目录下的 <c>index.json</c> / <c>blocklist.json</c>（docs/research/11 §三）。
    /// </summary>
    public string? MarketSource { get; init; }

    /// <summary>开启开发模拟副屏。</summary>
    public bool DevSimulation { get; init; }

    /// <summary>模拟副屏数量（默认 1）。</summary>
    public int DevSimulationCount { get; init; } = 1;

    /// <summary>
    /// 模拟副屏摆位：<c>right</c>（默认）/ <c>left</c> / <c>top</c> / <c>bottom</c>
    /// / <c>topright</c> / <c>topleft</c> / <c>bottomright</c> / <c>bottomleft</c>（四角斜接）。
    /// 用来验证「外接屏拼在主屏任意方向」的接缝几何（见 <see cref="Display.SimulatedDisplayTopology.Sides" />）。
    /// </summary>
    public string DevSimulationSide { get; init; } = Display.SimulatedDisplayTopology.DefaultSide;

    /// <summary>只显示仪表盘预览窗口（不接管）。</summary>
    public bool DevPreview { get; init; }

    /// <summary>把最终托盘提示文字打到日志（排版调试 / 目检用，不接管）。</summary>
    public bool UsagePreview { get; init; }

    /// <summary>启动即进入接管模式。</summary>
    public bool Takeover { get; init; }

    /// <summary>启动即打开设置窗口。</summary>
    public bool OpenSettings { get; init; }

    /// <summary>
    /// 静默启动（开机自启用）：不弹首次运行欢迎引导；顺利类状态播报不弹托盘气泡
    /// （图标两态已表明状态）；问题 / 异常与「对用户显式动作的应答」照弹。
    /// 任务栏图标闪烁的根因（隐藏消息窗口先建普通窗口再补样式）已无条件修掉，与本开关无关。
    /// </summary>
    public bool Silent { get; init; }

    /// <summary>启动即进入「编辑副屏布局」模式。</summary>
    public bool EditLayout { get; init; }

    /// <summary>启动即应用指定场景（名称或 id）。</summary>
    public string? Scene { get; init; }

    /// <summary>
    /// 安装指定的插件包（<c>.ScreenMate</c> / zip；文件关联的双击入口）。
    /// 没有实例在跑时随启动安装；已有实例在跑时由新实例转交（见 App 的转交逻辑）。
    /// </summary>
    public string? InstallPlugin { get; init; }

    /// <summary>诊断模式：页面自检、数据桥自检、DevTools（用户默认不开）。</summary>
    public bool Diagnostics { get; init; }

    /// <summary>诊断模式的环境变量开关（不便改命令行时用）。</summary>
    public const string DiagnosticsEnvironmentVariable = "SCREENMATE_DIAGNOSTICS";

    /// <summary>解析命令行参数（未识别的参数忽略）。</summary>
    public static CommandLineOptions Parse(string[]? args)
    {
        var options = new CommandLineOptions();
        if (args is null || args.Length == 0)
        {
            return options;
        }

        var updateNow = false;
        string? updateSource = null;
        string? marketSource = null;
        var devSimulation = false;
        var devSimulationCount = 1;
        var devSimulationSide = Display.SimulatedDisplayTopology.DefaultSide;
        var devPreview = false;
        var usagePreview = false;
        var takeover = false;
        var openSettings = false;
        var silent = false;
        var editLayout = false;
        string? scene = null;
        string? installPlugin = null;
        var diagnostics = false;

        for (var i = 0; i < args.Length; i++)
        {
            var arg = args[i];
            if (string.IsNullOrWhiteSpace(arg))
            {
                continue;
            }

            if (Is(arg, "--update-now"))
            {
                updateNow = true;
            }
            else if (Is(arg, "--update-source") && i + 1 < args.Length)
            {
                updateSource = args[++i];
            }
            else if (Is(arg, "--market-source") && i + 1 < args.Length)
            {
                marketSource = args[++i];
            }
            else if (Is(arg, "--install-plugin") && i + 1 < args.Length)
            {
                installPlugin = args[++i];
            }
            else if (Is(arg, "--dev-sim"))
            {
                devSimulation = true;

                // 后面紧跟一个数字就是模拟屏数量（不消费非数字参数）。
                if (i + 1 < args.Length
                    && int.TryParse(args[i + 1], out var count)
                    && count > 0)
                {
                    devSimulationCount = count;
                    i++;
                }
            }
            else if (Is(arg, "--dev-sim-side") && i + 1 < args.Length)
            {
                var side = args[++i];
                if (Display.SimulatedDisplayTopology.IsValidSide(side))
                {
                    devSimulationSide = side.ToLowerInvariant();
                }
            }
            else if (Is(arg, "--dev-preview"))
            {
                devPreview = true;
            }
            else if (Is(arg, "--tray-preview") || Is(arg, "--usage-preview"))
            {
                usagePreview = true;
            }
            else if (Is(arg, "--takeover"))
            {
                takeover = true;
            }
            else if (Is(arg, "--settings"))
            {
                openSettings = true;
            }
            else if (Is(arg, "--silent"))
            {
                silent = true;
            }
            else if (Is(arg, "--edit-layout"))
            {
                editLayout = true;
            }
            else if (Is(arg, "--scene") && i + 1 < args.Length)
            {
                scene = args[++i];
            }
            else if (Is(arg, "--diagnostics"))
            {
                diagnostics = true;
            }
        }

        return new CommandLineOptions
        {
            UpdateNow = updateNow,
            UpdateSource = updateSource,
            MarketSource = marketSource,
            DevSimulation = devSimulation,
            DevSimulationCount = devSimulationCount,
            DevSimulationSide = devSimulationSide,
            DevPreview = devPreview,
            UsagePreview = usagePreview,
            Takeover = takeover,
            OpenSettings = openSettings,
            Silent = silent,
            EditLayout = editLayout,
            Scene = scene,
            InstallPlugin = installPlugin,

            // 命令行开关与环境变量任一为真即开启诊断模式。
            Diagnostics = diagnostics || IsDiagnosticsEnabled(),
        };
    }

    /// <summary>诊断模式是否开启（命令行开关或环境变量）。</summary>
    public static bool IsDiagnosticsEnabled()
    {
        var value = Environment.GetEnvironmentVariable(DiagnosticsEnvironmentVariable);
        return value is "1" or "true" or "TRUE" or "yes";
    }

    private static bool Is(string arg, string name)
        => arg.Equals(name, StringComparison.OrdinalIgnoreCase);
}
