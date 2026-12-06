using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using ScreenMate.App.Interop;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 「全局隐藏系统光标」抗不抗得住应用自己的 <c>SetCursor</c> —— 决定性实验（诊断工具，
/// <c>--cursor-hide-test</c>）。
///
/// <para><b>为什么需要它</b>（docs/design/35 §七）：若应用接管鼠标时用的是**私有光标位图**
/// （不是系统槽位），我们裁不动它的位图 → 只能靠位置内缩挡住碎片 → 接缝处留下一条死区。
/// 要在不动系统的前提下同时做到「无死区 + 不漏」，只能在接缝带内
/// **接管光标的绘制权**：全局隐藏系统光标 + 自绘一个被主屏边缘裁掉的光标。</para>
///
/// <para><b>这个实验回答两件事</b>：</para>
/// <ol>
/// <li>全局隐藏（Magnification API 的 <c>MagShowSystemCursor</c>）到底怎么调用才真的隐藏
///     （参数是 BOOL 还是枚举？两个值都试一遍，看 <c>GetCursorInfo</c> 的
///     <c>CURSOR_SHOWING</c> 位有没有被清掉）；</li>
/// <li>隐藏期间**应用自己设置光标**（把鼠标划到文本框上 → 应用 <c>SetCursor(I-Beam)</c>）
///     会不会把光标「复活」——这决定自绘方案成不成立。</li>
/// </ol>
///
/// <para><b>用法</b>：<c>ScreenMate.App.exe --cursor-hide-test</c>。
/// 隐藏持续 15 秒（期间请把鼠标划到任意文本框上，让应用自己设置光标），
/// 结束后自动恢复。输出进日志与报告文件。</para>
/// </summary>
internal static class CursorHideTest
{
    private const int DurationSeconds = 15;

    [DllImport("magnification.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool MagShowSystemCursor(int show);

    public static void Run(Action<string>? log)
    {
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch (Exception)
        {
            // 控制台编码改不了就算了（输出还会进日志与报告文件）。
        }

        var report = new System.Text.StringBuilder();
        void Say(string message)
        {
            report.AppendLine(message);
            Console.WriteLine(message);
            log?.Invoke(message);
        }

        Say("===== 全局隐藏光标 · 抗 SetCursor 实验 =====");
        Say("[test] 先记录初始状态");

        var initial = Describe();
        Say($"[test] 初始：{initial}");

        // 基线必须是「光标可见」：否则「隐藏期间没复活」什么也证明不了
        // （可能本来就是隐藏的）。
        if (!initial.Contains("SHOWING=True"))
        {
            Say("[test] 基线不可见（此刻系统光标就没显示，多半是鼠标停在某个隐藏光标的应用上）");
            Say("[test] → 实验无效。请把鼠标移到普通窗口（如终端的文字区）再跑一次。");
            return;
        }

        // Magnification API 的参数语义有 BOOL / 枚举两种历史写法 → 两个值都试，
        // 以 GetCursorInfo 的 CURSOR_SHOWING 位为准。
        var hideArg = 1;
        var hidden = false;

        foreach (var arg in new[] { 1, 0 })
        {
            Say($"[test] 调用 MagShowSystemCursor({arg})");
            var ok = MagShowSystemCursor(arg);
            Thread.Sleep(300);
            var state = Describe();
            Say($"[test]   返回 {ok} → {state}");
            if (state.Contains("SHOWING=False"))
            {
                hideArg = arg;
                hidden = true;
                break;
            }
        }

        if (!hidden)
        {
            Say("[test] 两个参数都没能隐藏系统光标 → 全局隐藏不可用（自绘方案不成立）。");
            MagShowSystemCursor(0);
            return;
        }
        Say($"[test] 隐藏成功（参数 {hideArg}）。接下来 {DurationSeconds} 秒内请把鼠标划到任意文本框上，");
        Say("[test] 让应用自己设置光标（I-Beam / 手型），并盯住屏幕上光标有没有冒出来。");

        var resurrections = 0;
        try
        {
            for (var i = 0; i < DurationSeconds * 5; i++)
            {
                Thread.Sleep(200);
                var state = Describe();
                if (state.Contains("SHOWING=True"))
                {
                    resurrections++;
                    Say($"[test] 第 {i * 0.2:F1}s：光标又可见了！→ {state}");
                }
            }
        }
        finally
        {
            // 无论如何都要把系统光标还回去（实验中途异常/被杀也不能把光标留在隐藏态）。
            MagShowSystemCursor(0);
        }

        Say($"[test] 隐藏期间「光标重新可见」的采样次数：{resurrections}");
        Say(resurrections == 0
            ? "[test] 结论：应用自己 SetCursor **没有**让光标复活 → 全局隐藏扛得住 → 自绘方案成立。"
            : "[test] 结论：光标会被应用复活 → 全局隐藏扛不住 → 自绘方案不可行（需要别的路）。");

        Say("[test] 恢复显示系统光标");
        MagShowSystemCursor(0);
        Thread.Sleep(300);
        Say($"[test] 恢复后：{Describe()}");

        try
        {
            var dir = new AppPaths().LogDirectory;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"cursor-hide-test-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, report.ToString());
            Say($"[test] 报告已写入：{path}");
        }
        catch (Exception ex)
        {
            Say($"[test] 报告写文件失败：{ex.Message}");
        }
    }

    /// <summary>读当前光标状态（可见性 + 句柄）。</summary>
    private static string Describe()
    {
        try
        {
            var info = new NativeMethods.CURSORINFO
            {
                cbSize = Marshal.SizeOf<NativeMethods.CURSORINFO>(),
            };

            if (!NativeMethods.GetCursorInfo(out info))
            {
                return "GetCursorInfo 失败";
            }

            var showing = (info.flags & NativeMethods.CURSOR_SHOWING) != 0;
            return $"SHOWING={showing} hCursor={info.hCursor} flags=0x{info.flags:X}";
        }
        catch (Exception ex)
        {
            return $"读取异常：{ex.Message}";
        }
    }
}
