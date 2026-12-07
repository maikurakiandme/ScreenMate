using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 无接缝布局探针（诊断工具，docs/design/37）。
///
/// <list type="bullet">
/// <item><c>--seam-probe</c>：<b>只读</b>。用 <c>SDC_VALIDATE</c>（MSDN：<i>tests for the requested
///       topology… to determine whether it can be set</i>，与 <c>SDC_APPLY</c> 互斥）
///       问 Windows「这套布局认不认」，零副作用。</item>
/// <item><c>--seam-apply &lt;秒&gt;</c>：<b>会改显示配置</b>（需用户授权）。应用「无接缝布局」，
///       保持 N 秒供肉眼验证，然后自动还原。</item>
/// <item><c>--seam-restore</c>：从还原记录（或数据库）还原。</item>
/// </list>
///
/// <para>真正的读写实现都在 <see cref="DisplayArrangement"/> 里（与接管功能共用同一份）。</para>
/// </summary>
internal static class SeamProbe
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(int processId);

    private const int AttachParentProcess = -1;

    private const int ERROR_SUCCESS = 0;
    private const int ERROR_ACCESS_DENIED = 5;
    private const int ERROR_GEN_FAILURE = 31;
    private const int ERROR_NOT_SUPPORTED = 50;
    private const int ERROR_INVALID_PARAMETER = 87;
    private const int ERROR_BAD_CONFIGURATION = 1610;

    public static void Run(string[] args, Action<string>? log)
    {
        AttachParentConsole();

        var report = new StringBuilder();
        void Say(string message)
        {
            report.AppendLine(message);
            Console.WriteLine(message);
            log?.Invoke(message);
        }

        var applySeconds = ReadIntArg(args, "--seam-apply");
        var restore = args.Any(a => a.Equals("--seam-restore", StringComparison.OrdinalIgnoreCase));
        var shift = ReadShift(args);

        var arrangement = new DisplayArrangement(new AppPaths().LogDirectory);

        if (restore)
        {
            Say("===== 还原显示布局 =====");
            Say($"[probe] 还原结果：{(arrangement.Restore(Say) ? "成功" : "失败")}");
            WriteReport(report, Say);
            return;
        }

        if (shift is not null)
        {
            Say($"===== 任意位移实验（保持 {shift.Value.Seconds} 秒后自动还原）=====");
            Say("[probe] ⚠ 本模式会临时修改显示配置（不写数据库 → 重启即恢复用户原布局）。");
            ShiftAndRestore(Say, arrangement, shift.Value.Dx, shift.Value.Dy, shift.Value.Seconds);
            WriteReport(report, Say);
            return;
        }

        if (applySeconds > 0)
        {
            Say($"===== 应用无接缝布局（保持 {applySeconds} 秒后自动还原）=====");
            Say("[probe] ⚠ 本模式会临时修改显示配置（不写数据库 → 重启即恢复用户原布局）。");
            ApplyAndRestore(Say, arrangement, applySeconds);
            WriteReport(report, Say);
            return;
        }

        Say("===== 无接缝布局探针（只读，SDC_VALIDATE 不生效） =====");
        try
        {
            var topology = new Win32DisplayTopology();
            Say("[probe] 显示器（EnumDisplayMonitors，虚拟桌面物理像素）");
            foreach (var screen in topology.Screens)
            {
                Say($"[probe]   {(screen.IsPrimary ? "[主]" : "[副]")} {screen.Id}  \"{screen.Name}\"  rect=({screen.Rect})  dpi={screen.Dpi}");
            }

            if (!topology.HasSecondary)
            {
                Say("[probe] 只有一块屏 → 没有接缝可言，探针无事可做。");
            }
            else
            {
                ValidateCandidates(Say, topology);
            }
        }
        catch (Exception ex)
        {
            Say($"[probe] 探针异常：{ex}");
        }

        WriteReport(report, Say);
    }

    private static void WriteReport(StringBuilder report, Action<string> say)
    {
        try
        {
            var dir = new AppPaths().LogDirectory;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"seam-probe-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, report.ToString());
            say($"[probe] 报告已写入：{path}");
        }
        catch (Exception ex)
        {
            say($"[probe] 报告写文件失败：{ex.Message}");
        }
    }

    private static int ReadIntArg(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (args[i].Equals(name, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(args[i + 1], out var value))
            {
                return value;
            }
        }

        return 0;
    }

    // ---------------------------------------------------------------- 只读校验

    private static void ValidateCandidates(Action<string> say, Win32DisplayTopology topology)
    {
        using var snapshot = DisplayArrangement.CcdSnapshot.Capture(say);
        if (snapshot is null)
        {
            return;
        }

        say($"[probe] CCD：paths={snapshot.PathCount} modes={snapshot.ModeCount}  " +
            $"PATH stride={snapshot.PathStride}  MODE stride={snapshot.ModeStride} unionOffset={snapshot.ModeUnionOffset}");

        say("[probe] source 模式（桌面图像尺寸与**位置** —— 我们要改的就是 position）");
        foreach (var mode in snapshot.SourceModes)
        {
            say($"[probe]   idx={mode.Index}  {mode.Width}x{mode.Height}  position=({mode.X},{mode.Y})  pixelFormat={mode.PixelFormat}");
        }

        var primary = topology.Primary;
        var secondary = topology.SecondaryScreens[0];
        var secondaryMode = snapshot.SourceModes.FirstOrDefault(m => m.X == secondary.Rect.X && m.Y == secondary.Rect.Y);
        if (secondaryMode is null)
        {
            say($"[probe] ⚠ 找不到与副屏矩形 ({secondary.Rect}) 对应的 source 模式 → 跳过候选校验。");
            return;
        }

        say($"[probe] 主屏 rect=({primary})  副屏 rect=({secondary.Rect})  副屏 source 模式 idx={secondaryMode.Index}");

        var plan = SeamFreePlanner.Plan(primary, secondary.Id, secondary.Rect);
        say($"[probe] 无接缝方案：{plan.Kind}  {plan.From} → {plan.To}  Δy={plan.DeltaY}");

        var ink = new SeamFreePlanner.CursorInk(0, 46, 18, 40);
        var corner = SeamFreePlanner.ResidualCorner(primary, plan.To, ink);
        say($"[probe] 挪开后的残留角（按墨迹 右46 上18 下40 估算）：{(corner.IsEmpty ? "无" : corner.ToString())}");

        var work = snapshot.CloneModeBuffer();
        try
        {
            var offset = (secondaryMode.Index * snapshot.ModeStride) + snapshot.ModeUnionOffset + 12;

            say("[probe] 候选布局校验（SDC_VALIDATE | SDC_USE_SUPPLIED_DISPLAY_CONFIG —— **只测试，不生效**）");
            Validate(say, snapshot, work, offset, "A 现状（对照，应成功）", secondaryMode.X, secondaryMode.Y, false);
            Validate(say, snapshot, work, offset, $"B 副屏挪到主屏不共享边（本方案，Δy={plan.DeltaY}）", plan.To.X, plan.To.Y, false);
            Validate(say, snapshot, work, offset, "B' 同上 + ALLOW_CHANGES", plan.To.X, plan.To.Y, true);
            Validate(say, snapshot, work, offset, "C 副屏下移到主屏正下方", secondaryMode.X, primary.Bottom, false);
            Validate(say, snapshot, work, offset, "D 副屏右移 +64px（对照 docs/design/34「横向改不动」）", secondaryMode.X + 64, secondaryMode.Y, false);

            say("[probe] 判读：rc=0 = Windows 接受该布局（**不代表 apply 后不会重排**）；非 0 = 直接拒绝。");
        }
        finally
        {
            Marshal.FreeHGlobal(work);
        }
    }

    private static void Validate(
        Action<string> say,
        DisplayArrangement.CcdSnapshot snapshot,
        IntPtr modeBuffer,
        int positionOffset,
        string label,
        int newX,
        int newY,
        bool allowChanges)
    {
        DisplayArrangement.WriteInt32(modeBuffer, positionOffset, newX);
        DisplayArrangement.WriteInt32(modeBuffer, positionOffset + 4, newY);

        var flags = NativeMethods.SDC_VALIDATE | NativeMethods.SDC_USE_SUPPLIED_DISPLAY_CONFIG;
        if (allowChanges)
        {
            flags |= NativeMethods.SDC_ALLOW_CHANGES;
        }

        var rc = SetDisplayConfigRaw((uint)snapshot.PathCount, snapshot.PathBuffer, (uint)snapshot.ModeCount, modeBuffer, flags);
        say($"[probe]   {label}  →  position=({newX},{newY})  rc={Describe(rc)}");
    }

    // ---------------------------------------------------------------- 应用 / 还原

    private static void ApplyAndRestore(Action<string> say, DisplayArrangement arrangement, int seconds)
    {
        var topology = new Win32DisplayTopology();
        if (!topology.HasSecondary)
        {
            say("[probe] 只有一块屏 → 不做任何改动。");
            return;
        }

        var primary = topology.Primary;
        var secondary = topology.SecondaryScreens[0];
        var plan = SeamFreePlanner.Plan(primary, secondary.Id, secondary.Rect);

        say($"[probe] 无接缝方案：{plan.Kind}  {plan.From} → {plan.To}  Δy={plan.DeltaY}");

        if (!plan.NeedsMove)
        {
            say("[probe] 副屏已经与主屏不共享边 → 无需改动。");
            return;
        }

        if (!arrangement.TryMoveSource(secondary.Rect, plan.To, out var applied, say))
        {
            say("[probe] 应用失败。");
            return;
        }

        Thread.Sleep(1500);
        PrintTopology(say, "应用后");

        var ink = new SeamFreePlanner.CursorInk(0, 46, 18, 40);
        var corner = SeamFreePlanner.ResidualCorner(primary, applied, ink);
        say($"[probe] 残留角（按墨迹 右46 上18 下40 估算）：{(corner.IsEmpty ? "无" : corner.ToString())}");

        say($"[probe] 现在请肉眼验证 {seconds} 秒：");
        say("[probe]   ① 把鼠标推到主屏最右缘 / 最下缘 / 最上缘 —— 热点能到最后一列吗？");
        say("[probe]   ② 副屏边缘还有没有光标碎片（放大的鼠标）？");

        Thread.Sleep(Math.Clamp(seconds, 1, 900) * 1000);

        say($"[probe] 还原结果：{(arrangement.Restore(say) ? "成功" : "失败")}");
        Thread.Sleep(1000);
        PrintTopology(say, "还原后");
    }

    /// <summary>
    /// 任意位移实验：<c>--seam-shift &lt;dx&gt;,&lt;dy&gt; &lt;秒&gt;</c>。
    ///
    /// <para>用来回答「横向位置到底能不能程序化改」——34 号文档说不能（apply 后纹丝不动），
    /// 但它当时的实现可能结构体布局不对；本探针按字节打补丁，<c>SDC_VALIDATE</c> 也接受横向位移。
    /// 这个答案决定「副屏在主屏正上 / 正下方」时能不能消除接缝（那种情况只挪纵向消不掉）。</para>
    /// </summary>
    private static void ShiftAndRestore(Action<string> say, DisplayArrangement arrangement, int dx, int dy, int seconds)
    {

        var topology = new Win32DisplayTopology();
        if (!topology.HasSecondary)
        {
            say("[probe] 只有一块屏 → 不做任何改动。");
            return;
        }

        var secondary = topology.SecondaryScreens[0];
        var target = secondary.Rect.Moved(dx, dy);
        say($"[probe] 请求位移 dx={dx} dy={dy}：{secondary.Rect} → {target}");

        if (!arrangement.TryMoveSource(secondary.Rect, target, out var applied, say))
        {
            say("[probe] 应用失败。");
            return;
        }

        Thread.Sleep(1500);
        PrintTopology(say, "应用后");
        say($"[probe] 横向是否生效：{(applied.X == target.X ? "是 ✓" : $"否（请求 {target.X}，实际 {applied.X}）")}");
        say($"[probe] 纵向是否生效：{(applied.Y == target.Y ? "是 ✓" : $"否（请求 {target.Y}，实际 {applied.Y}）")}");

        Thread.Sleep(Math.Clamp(seconds, 1, 900) * 1000);

        say($"[probe] 还原结果：{(arrangement.Restore(say) ? "成功" : "失败")}");
        Thread.Sleep(1000);
        PrintTopology(say, "还原后");
    }

    private static (int Dx, int Dy, int Seconds)? ReadShift(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!args[i].Equals("--seam-shift", StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var parts = args[i + 1].Split(',');
            if (parts.Length == 3
                && int.TryParse(parts[0], out var dx)
                && int.TryParse(parts[1], out var dy)
                && int.TryParse(parts[2], out var seconds))
            {
                return (dx, dy, seconds);
            }
        }

        return null;
    }

    private static void PrintTopology(Action<string> say, string label)
    {
        var topology = new Win32DisplayTopology();
        say($"[probe] {label}的显示器矩形：");
        foreach (var screen in topology.Screens)
        {
            say($"[probe]   {(screen.IsPrimary ? "[主]" : "[副]")} {screen.Id}  rect=({screen.Rect})");
        }
    }

    [DllImport("user32.dll", EntryPoint = "SetDisplayConfig")]
    private static extern int SetDisplayConfigRaw(
        uint numPathArrayElements,
        IntPtr pathArray,
        uint numModeInfoArrayElements,
        IntPtr modeInfoArray,
        uint flags);

    private static string Describe(int rc) => rc switch
    {
        ERROR_SUCCESS => "0 (SUCCESS)",
        ERROR_ACCESS_DENIED => "5 (ACCESS_DENIED)",
        ERROR_GEN_FAILURE => "31 (GEN_FAILURE)",
        ERROR_NOT_SUPPORTED => "50 (NOT_SUPPORTED)",
        ERROR_INVALID_PARAMETER => "87 (INVALID_PARAMETER)",
        ERROR_BAD_CONFIGURATION => "1610 (BAD_CONFIGURATION)",
        _ => rc.ToString(),
    };

    private static void AttachParentConsole()
    {
        try
        {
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
}
