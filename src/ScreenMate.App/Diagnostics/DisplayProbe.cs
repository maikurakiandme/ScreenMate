using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 接缝几何探针（诊断工具，<c>--display-probe</c>）。
///
/// <para><b>看什么</b>（docs/design/35）：接缝处到底发生了什么——</para>
/// <list type="number">
/// <item>各显示器的虚拟桌面矩形、接缝方向、当前空洞宽度（虚拟接缝存在与否）；</item>
/// <item>**屏幕上此刻有没有光标被画出来**（应用接管鼠标并隐藏光标时为「不可见」）；</item>
/// <item>当前光标的形状与墨迹 → 光标贴主屏边缘时，碎片会落在哪里、有多少像素可见。</item>
/// </list>
///
/// <para><b>用法</b>：<c>ScreenMate.App.exe --display-probe</c>（在单实例互斥体之前分流，
/// 不影响正在运行的实例）。输出同时进日志与 <c>%APPDATA%\ScreenMate\logs\display-probe-*.txt</c>。</para>
///
/// <para><b>只读</b>：本工具**不改任何显示配置**。
/// （曾经想用代码造「虚拟接缝」，实测现代 Windows 不允许程序化改横向位置 → 见 docs/design/34。）</para>
/// </summary>
internal static class DisplayProbe
{
    private const int GapWidth = SeamGapPlanner.DefaultGapWidth;

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);

    private const int AttachParentProcess = -1;

    /// <summary>跑探针（结果写日志 + 控制台 + 一份独立报告文件）。</summary>
    public static void Run(string[] args, Action<string>? log)
    {
        AttachParentConsole();

        var report = new System.Text.StringBuilder();
        void Say(string message)
        {
            report.AppendLine(message);
            Write(log, message);
        }

        Say("===== 接缝几何探针 =====");

        // --watch <秒>：持续采样（游戏全屏时焦点在游戏上，从终端只能看到普通窗口状态；
        // 持续采样能记下游戏接管期间的可见性/来源变化）。
        var watch = ReadWatchSeconds(args);
        if (watch > 0)
        {
            Watch(Say, watch);
        }
        else
        {
            Report(Say);
        }

        try
        {
            var dir = new AppPaths().LogDirectory;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"display-probe-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, report.ToString());
            Say($"[probe] 报告已写入：{path}");
        }
        catch (Exception ex)
        {
            Say($"[probe] 报告写文件失败：{ex.Message}");
        }
    }

    /// <summary>读 <c>--watch &lt;秒&gt;</c> 参数（没给返回 0）。</summary>
    private static int ReadWatchSeconds(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals("--watch", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(args[i + 1], out var seconds))
            {
                return Math.Clamp(seconds, 1, 600);
            }
        }

        return 0;
    }

    /// <summary>
    /// 持续采样：每 500ms 读一次光标状态，**状态变化时**记一行（游戏接管期间的证据）。
    /// 探针本身不建窗口 → 不会抢焦点 → 可以先启动它，再切到全屏游戏。
    /// </summary>
    private static void Watch(Action<string> say, int seconds)
    {
        say($"[probe] 持续采样 {seconds} 秒（每 500ms 一次，状态变化才记）。");
        say("[probe] 现在可以把鼠标移到那个全屏应用里，让它接管鼠标。");

        var visibility = new CursorVisibilityProbe();
        string? lastKey = null;

        for (var i = 0; i < seconds * 2; i++)
        {
            Thread.Sleep(500);

            var visible = visibility.IsCursorVisible;
            var handle = visible ? SystemCursorReader.GetCurrentHandle() : IntPtr.Zero;
            var source = visible ? DescribeSlot(handle) : "（隐藏）";
            var key = $"{visible}|{source}|{handle}";

            if (key == lastKey)
            {
                continue;
            }

            lastKey = key;
            var metrics = new Win32CursorMetrics((_, _) => 96, null).GetMetrics();
            var ink = CursorBoundary.GetInk(metrics, 96);
            say($"[probe] {i * 0.5:F1}s  可见={visible}  {source}  形状={metrics.Width}x{metrics.Height} 热点=({metrics.HotspotX},{metrics.HotspotY}) 墨迹 左{ink.Left} 右{ink.Right} 上{ink.Up} 下{ink.Down}");
        }

        say("[probe] 采样结束。");
    }

    /// <summary>只读报告：显示器 / 接缝 / 光标可见性 / 碎片落点。</summary>
    private static void Report(Action<string> say)
    {
        var topology = new Win32DisplayTopology();
        var primary = topology.Primary;

        say("[probe] 显示器（虚拟桌面矩形，物理像素）");
        foreach (var screen in topology.Screens)
        {
            say($"[probe]   {(screen.IsPrimary ? "[主]" : "[副]")} {screen.Id}  \"{screen.Name}\"  rect=({screen.Rect})  dpi={screen.Dpi}");
        }

        var others = topology.SecondaryScreens
            .Select(s => new SeamGapMonitor(s.Id, s.Rect))
            .ToList();

        if (others.Count == 0)
        {
            say("[probe] 只有一块屏 → 没有接缝可言。");
            return;
        }

        var plan = SeamGapPlanner.PlanOpenGap(primary, others, GapWidth);

        say($"[probe] 接缝分析（主屏 rect=({primary})，目标空洞宽度 {GapWidth}px）");
        foreach (var seam in plan.Seams)
        {
            var side = seam.Side switch
            {
                SeamSide.Left => "左",
                SeamSide.Right => "右",
                SeamSide.Top => "上",
                SeamSide.Bottom => "下",
                _ => "?",
            };

            say($"[probe]   {seam.DeviceId}  方向={side}  当前空洞={seam.Gap}px  另一轴重叠={seam.Overlap}px  紧贴={(seam.Gap == 0 ? "是" : "否")}");
        }

        // 光标可见性：应用接管鼠标时可能自己藏了光标 → 没有任何墨迹会越过接缝。
        var visibility = new CursorVisibilityProbe();
        var visible = visibility.IsCursorVisible;
        say($"[probe] 光标可见性：{(visible ? "可见（屏幕上有光标）" : "不可见（应用隐藏了系统光标 → 无墨迹越界，位置无需内缩）")}");

        // 当前光标是不是**系统槽位**？→ 决定我们的位图裁剪（docs/design/21）是否有效：
        // 是槽位 → 我们能把位图在接缝侧裁透明 → 无死区无漏出；
        // 是私有光标 → 裁不动 → 只能钳位置（死区 = 墨迹宽）。
        var handle = SystemCursorReader.GetCurrentHandle();
        var slotName = DescribeSlot(handle);
        say($"[probe] 当前光标来源：{slotName}");

        var metrics = new Win32CursorMetrics((_, _) => primaryDpi(topology), null).GetMetrics();
        var ink = CursorBoundary.GetInk(metrics, primaryDpi(topology));

        var clipper = new Win32CursorClipper();
        var hasPos = clipper.TryGetCursorPosition(out var cx, out var cy);
        say("[probe] 光标现状");
        say($"[probe]   位置={(hasPos ? $"({cx},{cy})" : "取不到")}  形状={metrics.Width}x{metrics.Height}@96dpi  热点=({metrics.HotspotX},{metrics.HotspotY})");
        say($"[probe]   墨迹(96dpi) 左{metrics.InkLeft} 右{metrics.InkRight} 上{metrics.InkUp} 下{metrics.InkDown} → 按主屏 {primaryDpi(topology)}dpi 换算后 左{ink.Left} 右{ink.Right} 上{ink.Up} 下{ink.Down} 物理像素");

        say("[probe] 碎片落点判定（光标贴主屏边缘时）");
        foreach (var seam in plan.Seams)
        {
            var extent = seam.Side switch
            {
                SeamSide.Right => ink.Right,
                SeamSide.Left => ink.Left,
                SeamSide.Bottom => ink.Down,
                SeamSide.Top => ink.Up,
                _ => 0,
            };

            if (extent <= 0)
            {
                say($"[probe]   {seam.DeviceId}：该方向没有墨迹 → 不会溢出");
                continue;
            }

            var visiblePixels = extent - seam.Gap;
            var verdict = visiblePixels <= 0
                ? "落在空洞里 → 不可见 ✓"
                : $"有 {visiblePixels}px 会画到 {seam.DeviceId} 上（可见）";

            say($"[probe]   {seam.DeviceId}：溢出 {extent}px，空洞 {seam.Gap}px → {verdict}");
        }

        say("[probe] 目视验证步骤：把鼠标移到主屏最靠近该接缝的边缘，停住，看另一块屏的边缘是否还有光标碎片。");
    }

    /// <summary>
    /// 判定当前光标是不是系统槽位里的那一个（决定「位图接缝裁剪」能不能生效）。
    /// 私有光标（应用自绘资源）→ 裁不动 → 只能钳位置。
    /// </summary>
    private static string DescribeSlot(IntPtr handle)
    {
        if (handle == IntPtr.Zero)
        {
            return "取不到光标句柄（隐藏态）";
        }

        foreach (var id in NativeMethods.SystemCursorIds)
        {
            try
            {
                var shared = NativeMethods.LoadCursor(IntPtr.Zero, (IntPtr)id);
                if (shared != IntPtr.Zero && shared == handle)
                {
                    return $"系统槽位 0x{id:X}（我们的位图裁剪**有效** → 无死区、无漏出）";
                }
            }
            catch (Exception)
            {
                // 读不到就继续试下一个。
            }
        }

        return "私有光标（应用自绘资源 → 我们的裁剪**无效**，只能钳位置：死区 = 墨迹宽）";
    }

    private static int primaryDpi(Win32DisplayTopology topology)
    {
        var primary = topology.Screens.FirstOrDefault(s => s.IsPrimary);
        return primary?.Dpi ?? CursorBoundary.DefaultDpi;
    }

    private static void AttachParentConsole()
    {
        try
        {
            // 本程序是 WinExe（没有自己的控制台）→ 直接 Console.WriteLine 写不到调用者的终端。
            // 挂到父进程的控制台上，探针输出才能在终端里直接看到。
            if (!AttachConsole(AttachParentProcess))
            {
                return;
            }

            var stdout = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
            Console.SetOut(stdout);
        }
        catch (Exception)
        {
            // 挂不上就算了：输出仍然进日志与报告文件。
        }
    }

    private static void Write(Action<string>? log, string message)
    {
        Console.WriteLine(message);
        log?.Invoke(message);
    }
}
