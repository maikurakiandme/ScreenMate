using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using System.Threading;
using ScreenMate.App.Interop;
using ScreenMate.Core.Display;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 接缝死区实测探针（诊断工具，<c>--cursor-edge-probe</c>）。
///
/// <para><b>量什么</b>：把鼠标顶到主屏靠接缝的那条边，然后读回：
/// <b>裁剪矩形的右缘</b>（<c>GetClipCursor</c>）与<b>光标实际能到的最右位置</b>
/// （<c>GetCursorPos</c>，可能被应用的 16ms 硬约束拉回）。
/// 两者之差 = <b>死区宽度</b>（用户说的「接缝处一个鼠标宽够不到」）。</para>
///
/// <para>纯测量：只移动鼠标 + 读状态，<b>不改任何设置</b>。</para>
/// </summary>
internal static class CursorEdgeProbe
{
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetCursorPos(int x, int y);

    public static void Run(Action<string>? log)
    {
        try
        {
            Console.OutputEncoding = System.Text.Encoding.UTF8;
        }
        catch (Exception)
        {
            // 编码改不了就算了。
        }

        var report = new System.Text.StringBuilder();
        void Say(string message)
        {
            report.AppendLine(message);
            Console.WriteLine(message);
            log?.Invoke(message);
        }

        Say("===== 接缝死区实测 =====");

        var topology = new Win32DisplayTopology();
        var primary = topology.Primary;
        var secondary = topology.SecondaryScreens.FirstOrDefault();
        Say($"[probe] 主屏 rect=({primary})");
        if (secondary is null)
        {
            Say("[probe] 没有副屏 → 没有接缝。");
            return;
        }

        Say($"[probe] 副屏 rect=({secondary.Rect})");

        // 只测「副屏在右边」这一侧（v1 只支持一块外屏）。
        if (secondary.Rect.X < primary.Right)
        {
            Say("[probe] 副屏不在主屏右侧，跳过（右缘接缝不适用）。");
            return;
        }

        var clipper = new Win32CursorClipper();
        var y = Math.Max(primary.Y + 10, secondary.Rect.Y + 10);

        // ① 顶到接缝：先往右推到位，再等应用的硬约束循环稳定。
        for (var i = 0; i < 20; i++)
        {
            SetCursorPos(primary.Right - 1, y);
            Thread.Sleep(30);
        }

        Thread.Sleep(400);

        // ② 读回：裁剪矩形 vs 光标实际位置。
        var clip = clipper.GetCurrentClip();
        var hasPos = clipper.TryGetCursorPosition(out var cx, out var cy);
        var cursorRight = hasPos ? cx : 0;

        Say($"[probe] 裁剪矩形 = {(clip is null ? "无（未裁剪）" : clip.Value.ToString())}");
        Say($"[probe] 光标位置 = {(hasPos ? $"({cx},{cy})" : "取不到")}");

        if (clip is not null)
        {
            var inset = primary.Right - clip.Value.Right;
            Say($"[probe] 裁剪矩形右缘离主屏右缘 = {inset} 物理像素（{inset / 2.0:F1} 逻辑像素 @200%）");
            Say(inset <= 0
                ? "[probe] → 无死区：光标能贴到主屏最后一列 ✓"
                : "[probe] → **存在死区**：接缝这一侧够不到最后 " + inset + " 物理像素。");
        }

        var reach = primary.Right - cursorRight;
        Say($"[probe] 光标实际最右位置离主屏右缘 = {reach} 物理像素（{reach / 2.0:F1} 逻辑像素 @200%）");

        try
        {
            var dir = new AppPaths().LogDirectory;
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, $"cursor-edge-probe-{DateTime.Now:yyyyMMdd-HHmmss}.txt");
            File.WriteAllText(path, report.ToString());
            Say($"[probe] 报告已写入：{path}");
        }
        catch (Exception ex)
        {
            Say($"[probe] 报告写文件失败：{ex.Message}");
        }
    }
}
