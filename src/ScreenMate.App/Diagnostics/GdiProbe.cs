using System;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using ScreenMate.App.Interop;
using ScreenMate.App.Tray;
using ScreenMate.Core.Tray;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// GDI 对象泄漏探针（诊断工具，<c>--gdi-probe</c>）。
///
/// <para><b>背景</b>：2026-12-02 真机事故 —— 托盘右键菜单不显示、托盘信息区变白板、程序崩溃。
/// Windows 事件日志给出的根因是 <c>GDIObjectLeak</c>（WER 事件 1001）：
/// 进程的 GDI 对象数打满 10000 → 所有依赖 GDI 的绘制（ToolStrip 菜单、GetDC、
/// WPF 渲染目标）全部失败 → 菜单画不出来、窗口变白板、进程崩。
/// 真凶是 <c>GetIconInfo</c> 返回的两张位图没 <c>DeleteObject</c>（docs/design/28）。</para>
///
/// <para><b>用法</b>：<c>ScreenMate.App.exe --gdi-probe</c>（在单实例互斥体之前分流，
/// 不影响正在运行的实例）。逐个跑「可疑热路径」，打印每段前后的 GDI 对象数 ——
/// 正常路径的增量应该是 0。</para>
/// </summary>
internal static class GdiProbe
{
    private const uint GR_GDIOBJECTS = 0;
    private const uint GR_USEROBJECTS = 1;

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint GetGuiResources(IntPtr hProcess, uint uiFlags);

    private static uint Gdi() => GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, GR_GDIOBJECTS);

    private static uint User() => GetGuiResources(System.Diagnostics.Process.GetCurrentProcess().Handle, GR_USEROBJECTS);

    /// <summary>跑一遍探针（结果同时写控制台与日志）。</summary>
    /// <param name="log">日志回调（可空）。</param>
    /// <returns>全部通过（每段的第二轮增量 ≈ 0，无线性泄漏）。</returns>
    public static bool Run(Action<string>? log = null)
    {
        // 输出统一 UTF-8（默认按系统 ANSI 编，CI 日志里中文会花）。
        Console.OutputEncoding = System.Text.Encoding.UTF8;

        // 硬崩兑底：managed 未处理异常至少留下一行痕迹（无栈硬崩则靠每段的 run 行定位）。
        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write(log, $"[probe] ★未处理异常（进程即将退出）：{e.ExceptionObject}");

        Write(log, $"[probe] baseline gdi={Gdi()} user={User()}");
        var ok = true;

        ok &= Measure(log, "SystemCursorReader.ReadCurrent x300", 300, () =>
        {
            SystemCursorReader.ReadCurrent();
        });

        var metrics = new Win32CursorMetrics((_, _) => 96);
        ok &= Measure(log, "Win32CursorMetrics.GetMetrics x300", 300, () =>
        {
            metrics.GetMetrics();
        });

        ok &= Measure(log, "TrayTooltipText.Compose x200", 200, () =>
        {
            TrayTooltipText.Compose(new[]
            {
                new TrayInfoSection("probe", "brand", "Brand",
                    new[]
                    {
                        new TrayInfoEntry("5h", 43, "17:14重置"),
                        new TrayInfoEntry("周", 92, "11-30重置", Low: true),
                    },
                    Accent: "#FF6452",
                    AccentTo: "#9A0010"),
            });
        });

        ok &= Measure(log, "WinForms NotifyIcon + 菜单 x20", 20, () =>
        {
            using var icon = new System.Windows.Forms.NotifyIcon
            {
                Icon = System.Drawing.SystemIcons.Application,
                Text = "probe",
                Visible = true,
            };
            using var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add("一");
            menu.Items.Add("二");
            icon.ContextMenuStrip = menu;
            menu.Show(new System.Drawing.Point(200, 200));
            Pump();
            menu.Close();
            icon.Visible = false;
        });

        // 接缝裁剪光标：换图 / 还原循环（每次都新建位图与光标句柄）。
        // 换图器只建一个（它会拉起一个光标看门狗子进程，建 30 个太吵）。
        // ⚠️ CI 会话跳过（与「菜单重建」同因）：无 shell 服务会话里动全局光标会**无规律硬崩**
        // （无异常栈、死点还会漂移，2026-12-13 三次实测崩过 1 次）→ 留着就是 33% 随机红；
        // 本地自检照跑，真机回归另有覆盖。
        if (IsCiSession)
        {
            Write(log, "[probe] CursorSlotSwapper 换图/还原 x300：CI 会话跳过（无 shell 服务会话硬崩；本地自检照跑）");
        }
        else
        {
            var swapper = new CursorSlotSwapper(message => Write(log, $"[probe]   swapper: {message}"));
            swapper.Prepare(96);
            var swapResult = "n/a";
            ok &= Measure(log, "CursorSlotSwapper 换图/还原 x300", 300, () =>
            {
                for (var i = 0; i < 10; i++)
                {
                    swapResult = swapper.TryApply(new ScreenMate.Core.Takeover.CursorClipDepth(20, -1, -1, -1)).ToString();
                    swapper.Restore();
                }
            });

            swapper.Dispose();

            Write(log, $"[probe] 接缝裁剪换图结果：{swapResult}（Applied = 读回校验通过 = 裁剪位图确实生效）");
        }

        // 托盘菜单「每次打开重建」（托盘右键的实际路径）。
        // ⚠️ CI 会话跳过（与「光标换图」同因）：无 shell 服务会话里动 shell 资源会无规律硬崩
        // （无异常栈，2026-12-13 实测两次死在这段）；它是「受害者演示」而非防泄漏判据本体
        // （本体是上面的 GetIconInfo 热路径）→ CI 跳过，本地自检照跑。
        if (IsCiSession)
        {
            Write(log, "[probe] ContextMenuStrip 重建 + 打开 x20：CI 会话跳过（无 shell 服务会话硬崩；本地自检照跑）");
        }
        else
        {
            ok &= Measure(log, "ContextMenuStrip 重建 + 打开 x20", 20, () =>
            {
                var menu = new System.Windows.Forms.ContextMenuStrip();
                for (var i = 0; i < 20; i++)
                {
                    menu.Items.Clear();
                    menu.Items.Add(new System.Windows.Forms.ToolStripMenuItem("项"));
                    menu.Show(new System.Drawing.Point(200, 200));
                    Pump();
                    menu.Close();
                }

                menu.Dispose();
            });
        }

        Write(log, $"[probe] final gdi={Gdi()} user={User()}");
        Write(log, ok ? "[probe] GDI 增量检查：通过（无线性泄漏）" : "[probe] GDI 增量检查：**失败**（第二轮增量未收敛，见上）");
        return ok;
    }

    /// <summary>是否 GitHub Actions 会话（无 shell 服务会话，个别 WinForms 路径会硬崩）。</summary>
    private static bool IsCiSession
        => string.Equals(Environment.GetEnvironmentVariable("GITHUB_ACTIONS"), "true", StringComparison.Ordinal);

    /// <summary>
    /// 跑两轮同样的热路径，比较两轮的 GDI 增量：
    /// 一次性分配 / 懒缓存只在第一轮出现（第二轮 ≈ 0）；**真泄漏每轮都涨**（第二轮不收敛）。
    /// 判据是「第二轮增量 ≤ 2」——单看一轮的 Δ 会把一次性分配误判成泄漏（真机踩过）。
    /// 第二轮不收敛先**复测一轮**再判：瞬时抖动（后台进程换光标 / 句柄在途释放）实测造出过
    /// Δ3 的假信号（2026-12-13）；真泄漏每轮都涨，复测照样不收敛。
    /// 段内异常不再连坐整个探针：打印后该段判 FAIL，其余段照跑。
    /// </summary>
    private static bool Measure(Action<string>? log, string name, int iterations, Action action)
    {
        Write(log, $"[probe] run: {name}");

        if (!TryMeasure(iterations, action, out var first, out var second, out var error))
        {
            Write(log, $"[probe] {name}: ★段内异常 {error}（未完成，判 FAIL）");
            return false;
        }

        if (second <= 2)
        {
            Write(log, Describe(name, first, second, iterations, retry: false, ok: true));
            return true;
        }

        Write(log, $"[probe] {name}: ★第二轮 Δ{second} 未收敛，复测一轮排除瞬时抖动");
        if (!TryMeasure(iterations, action, out var retryFirst, out var retrySecond, out error))
        {
            Write(log, $"[probe] {name}: ★段内异常 {error}（复测未完成，判 FAIL）");
            return false;
        }

        var ok = retrySecond <= 2;
        Write(log, Describe(name, retryFirst, retrySecond, iterations, retry: true, ok));
        return ok;
    }

    private static bool TryMeasure(int iterations, Action action, out long first, out long second, out string error)
    {
        first = 0;
        second = 0;
        error = string.Empty;
        try
        {
            var before = Gdi();
            for (var i = 0; i < iterations; i++)
            {
                action();
            }

            var mid = Gdi();
            for (var i = 0; i < iterations; i++)
            {
                action();
            }

            var after = Gdi();
            first = (long)mid - before;
            second = (long)after - mid;
            return true;
        }
        catch (Exception ex)
        {
            error = $"{ex.GetType().Name}: {ex.Message}";
            return false;
        }
    }

    private static string Describe(string name, long first, long second, int iterations, bool retry, bool ok)
        => $"[probe] {name}{(retry ? "（复测）" : string.Empty)}: 第一轮 Δ{first}，第二轮 Δ{second}（{(double)second / iterations:F2}/次）{(ok ? "通过" : "★泄漏嫌疑")}";

    private static void Write(Action<string>? log, string message)
    {
        Console.WriteLine(message);
        log?.Invoke(message);
    }

    /// <summary>跑一小段消息循环（让 WPF/WinForms 完成布局与绘制）。</summary>
    private static void Pump()
    {
        var frame = new DispatcherFrame();
        Dispatcher.CurrentDispatcher.BeginInvoke(
            DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        Dispatcher.PushFrame(frame);
    }
}
