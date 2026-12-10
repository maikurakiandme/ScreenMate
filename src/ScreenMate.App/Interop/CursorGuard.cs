using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 接缝区光标的「看门狗」子进程。
///
/// <para><b>为什么需要它</b>：接管期间我们会**全局隐藏系统光标**
/// （放大 API <c>MagShowSystemCursor</c>，状态是系统级的、不按进程计数）。
/// 万一主进程崩了 / 被强杀，系统光标会一直消失、鼠标会卡在主屏边缘 —— 用户会以为鼠标坏了。
/// 所以在接管开始前拉起一个子进程：它等主进程退出，然后把光标显隐、裁剪矩形、
/// 显示布局全部恢复回来（ClipCursor 不会随进程退出自动解除，backlog R9）。
///
/// <para><b>为什么必须独立进程</b>：主进程都没了，同进程里没人能恢复光标。
/// </para>
/// </summary>
public static class CursorGuard
{
    /// <summary>看门狗模式的命令行参数：<c>--cursor-guard &lt;父进程 pid&gt;</c>。</summary>
    public const string GuardArgument = "--cursor-guard";

    /// <summary>看门狗最长等待时间（毫秒）：12 小时。超时也会恢复光标。</summary>
    private const uint MaxWaitMilliseconds = 12 * 60 * 60 * 1000;

    /// <summary>
    /// 如果是以看门狗模式启动的，就在这里把整个流程跑完并返回 true
    /// （调用方据此**不要**再启动 WPF 主程序）。
    /// </summary>
    public static bool TryRunGuard(string[] args, Action<string>? log = null)
    {
        var parentPid = ParseParentPid(args);
        if (parentPid <= 0)
        {
            return false;
        }

        log?.Invoke($"[光标看门狗] 启动，等待主进程 {parentPid} 退出。");

        var handle = NativeMethods.OpenProcess(NativeMethods.PROCESS_SYNCHRONIZE, false, parentPid);
        if (handle == IntPtr.Zero)
        {
            // 主进程已经不在了 → 直接恢复光标（可能正是它崩了）。
            log?.Invoke("[光标看门狗] 打不开主进程句柄，直接恢复系统光标。");
            RestoreCursorClip(log);
            RestoreSystemCursor(log);
            RestoreDisplayArrangement(log);
            return true;
        }

        try
        {
            var result = NativeMethods.WaitForSingleObject(handle, MaxWaitMilliseconds);
            if (result != NativeMethods.WAIT_OBJECT_0)
            {
                log?.Invoke($"[光标看门狗] 等待主进程结束超时（{result}），仍会恢复系统光标。");
            }
        }
        finally
        {
            NativeMethods.CloseHandle(handle);
        }

        log?.Invoke("[光标看门狗] 主进程已退出，恢复系统光标。");
        RestoreCursorClip(log);
        RestoreSystemCursor(log);
        RestoreDisplayArrangement(log);
        return true;
    }

    /// <summary>
    /// 解除光标裁剪（ClipCursor 是会话级状态，主进程死了不会自动解除，
    /// 会把鼠标卡在主屏边缘 —— 2026-12-05 真机，backlog R9）。看门狗无条件解除：
    /// 能拉起看门狗就意味着主进程动过会话级状态，宁可顺手解除也别让用户拔不出来。
    /// </summary>
    private static void RestoreCursorClip(Action<string>? log)
    {
        try
        {
            if (NativeMethods.ClipCursor(IntPtr.Zero))
            {
                log?.Invoke("[光标看门狗] 光标裁剪已解除。");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[光标看门狗] 解除光标裁剪失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 主进程崩了 → 把显示布局还原成用户原本的样子（docs/design/37）。
    ///
    /// <para><b>只在有还原记录时才动</b>：没有记录说明主进程从未改过布局，
    /// 这时去碰显示配置（<c>SDC_USE_DATABASE_CURRENT</c>）只会把用户自己刚调的设置冲掉。</para>
    /// </summary>
    private static void RestoreDisplayArrangement(Action<string>? log)
    {
        try
        {
            var arrangement = new DisplayArrangement(new AppPaths().LogDirectory);
            if (!arrangement.HasRestoreRecord)
            {
                return;
            }

            log?.Invoke("[光标看门狗] 发现显示布局还原记录 → 还原。");
            arrangement.Restore(log);
        }
        catch (Exception ex)
        {
            log?.Invoke($"[光标看门狗] 还原显示布局失败：{ex.Message}");
        }
    }

    /// <summary>
    /// 拉起看门狗子进程。返回 false 表示拉不起来
    /// → 调用方**不允许隐藏系统光标**（否则崩溃时光标就回不来了）。
    ///
    /// <para><b>幂等</b>：一个进程就够（它等的是「主进程退出」，多拉只是浪费）。
    /// 接管入口 / 光标槽位替换 / 无接缝布局都会调到这里，靠同一个标志去重。</para>
    /// </summary>
    public static bool Start(int parentPid, Action<string>? log = null)
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return true;
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            Interlocked.Exchange(ref _started, 0);
            log?.Invoke("[光标看门狗] 找不到主程序路径，无法拉起看门狗。");
            return false;
        }

        try
        {
            var info = new ProcessStartInfo(exe)
            {
                Arguments = $"{GuardArgument} {parentPid}",
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = AppContext.BaseDirectory,
            };

            var process = Process.Start(info);
            if (process is null)
            {
                Interlocked.Exchange(ref _started, 0);
                log?.Invoke("[光标看门狗] 子进程启动失败。");
                return false;
            }

            log?.Invoke($"[光标看门狗] 已拉起子进程 pid={process.Id}。");
            return true;
        }
        catch (Exception ex)
        {
            Interlocked.Exchange(ref _started, 0);
            log?.Invoke($"[光标看门狗] 子进程启动异常：{ex.Message}");
            return false;
        }
    }

    /// <summary>看门狗是否已拉起（0 = 未拉起；拉起后一个进程守到主进程退出）。</summary>
    private static int _started;

    /// <summary>
    /// 恢复系统光标（三道保险全上，各自兜异常）：
    /// ① <c>SPI_SETCURSORS</c>：把全部系统光标重置为注册表默认——
    ///    接缝裁剪换掉过槽位位图（docs/design/21），崩溃后这是唯一的一键恢复；
    /// ② 未文档化的 <c>user32!ShowSystemCursor</c>：显隐状态兜底；
    /// ③ 放大 API：<c>MagShowSystemCursor</c>，最后一道。
    /// </summary>
    public static void RestoreSystemCursor(Action<string>? log = null)
    {
        try
        {
            if (NativeMethods.SystemParametersInfo(NativeMethods.SPI_SETCURSORS, 0, IntPtr.Zero, 0))
            {
                log?.Invoke("[光标看门狗] 系统光标已重置为注册表默认（SPI_SETCURSORS）。 ");
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[光标看门狗] SPI_SETCURSORS 失败：{ex.Message}");
        }

        try
        {
            var proc = GetProcAddress(GetModuleHandle("user32.dll"), "ShowSystemCursor");
            if (proc != IntPtr.Zero)
            {
                var show = Marshal.GetDelegateForFunctionPointer<ShowSystemCursorDelegate>(proc);
                show(true);
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[光标看门狗] ShowSystemCursor 失败：{ex.Message}");
        }

        try
        {
            if (NativeMethods.MagInitialize())
            {
                NativeMethods.MagShowSystemCursor(true);
                NativeMethods.MagUninitialize();
            }
        }
        catch (Exception ex)
        {
            log?.Invoke($"[光标看门狗] 放大 API 恢复光标失败：{ex.Message}");
        }
    }

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate bool ShowSystemCursorDelegate(bool show);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("kernel32.dll", CharSet = CharSet.Ansi, ExactSpelling = true)]
    private static extern IntPtr GetProcAddress(IntPtr hModule, [MarshalAs(UnmanagedType.LPStr)] string lpProcName);

    /// <summary>从命令行里解析父进程 pid。</summary>
    private static int ParseParentPid(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (!string.Equals(args[i], GuardArgument, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            return int.TryParse(args[i + 1], out var pid) ? pid : 0;
        }

        return 0;
    }
}
