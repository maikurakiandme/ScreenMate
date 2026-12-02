using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Automation;
using ScreenMate.App.Interop;

namespace ScreenMate.App.Tray;

/// <summary>
/// 定位托盘（通知区域）里 ScreenMate 图标的屏幕矩形 —— 悬停检测用。
///
/// <para><b>为什么需要它</b>：托盘图标的悬停事件在「溢出区」（图标被折叠进「^」弹窗）里
/// **根本不会触发**（WinForms NotifyIcon.MouseMove 收不到，system tooltip 也不出现）。
/// 而用户机器上托盘一拥挤图标就会被折叠 —— 这是最常见的情况，不是边角。
/// 唯一能同时覆盖「可见区」和「溢出区」的办法是问 UI Automation：
/// 两种情况下图标都是一个名为 ScreenMate 的按钮（托盘弹出窗里是 SystemTray.NormalButton）。</para>
///
/// <para><b>只查托盘相关窗口，绝不遍历整个桌面</b>（2026-12-02 真机事故，docs/design/27）：
/// 旧实现是「枚举桌面所有顶层窗口 → 每个窗口再 FindAll(Descendants) 走完整棵 UIA 子树」。
/// UIA 子树的规模完全由<em>别的程序</em>决定：本机实测 OrpheusBrowserHost 一棵子树就要
/// <b>9.2 秒</b>，Edge 80ms，其余加起来 ~130ms —— 而这一切跑在 <b>UI 线程</b>上。
/// 后果：光标一靠近任务栏，UI 线程就被卡住 9~20 秒 → 整个程序「未响应」、
/// 托盘浮窗永远弹不出来、系统整体发卡（Windows 还会记一条 AppHang）。
/// 现在改成：先用 Win32 <c>EnumWindows</c> 挑出托盘相关的顶层窗口（任务栏 / 溢出浮层，
/// 一共 2~4 个、每棵子树几十个元素），再在这些窗口里找 —— 实测 20~40ms，且与第三方程序无关。</para>
///
/// <para>代价：UIA 调用本身仍可能遇到不响应/providers 卡住，所以调用方
/// （<see cref="TrayIconController"/>）必须放到后台线程跑，UI 线程一秒都不能等它。</para>
/// </summary>
internal static class TrayIconLocator
{
    /// <summary>托盘图标的 UIA 名称（= 可执行文件的产品名；托盘提示文字为空时 shell 用它）。</summary>
    public const string IconName = "ScreenMate";

    /// <summary>托盘按钮的 UIA 类名前缀（可见区与溢出区都是 SystemTray.*）——用来排除同名窗口。</summary>
    private const string TrayButtonClassPrefix = "SystemTray";

    /// <summary>
    /// 托盘相关的顶层窗口类名。
    ///
    /// <list type="bullet">
    /// <item><c>Shell_TrayWnd</c> / <c>Shell_SecondaryTrayWnd</c>：主屏 / 副屏任务栏（图标在可见区时）；</item>
    /// <item><c>TopLevelWindowForOverflowXamlIsland</c>：Win11 溢出区弹层（XAML 岛，图标被折叠时）；</item>
    /// <item><c>NotifyIconOverflowWindow</c>：旧版 Windows 的溢出区弹层。</item>
    /// </list>
    /// </summary>
    private static readonly string[] KnownTrayWindowClasses =
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "TopLevelWindowForOverflowXamlIsland",
        "NotifyIconOverflowWindow",
    };

    /// <summary>
    /// 找托盘里 ScreenMate 图标的矩形（物理像素）。找不到返回 false。
    ///
    /// <para><b>线程</b>：可以在后台线程调用（UIA 客户端线程安全），但<b>不要</b>在 UI 线程调用
    /// —— 第三方窗口的 UIA provider 慢一点就会把界面卡死（见类注释里的事故记录）。</para>
    /// </summary>
    public static bool TryGetIconRect(out NativeMethods.RECT rect)
    {
        rect = default;

        try
        {
            var nameCondition = new PropertyCondition(AutomationElement.NameProperty, IconName);

            foreach (var hwnd in TrayWindows())
            {
                AutomationElement window;
                try
                {
                    window = AutomationElement.FromHandle(hwnd);
                }
                catch (Exception)
                {
                    // 窗口刚好被关掉（溢出区弹层随时会消失）→ 跳过。
                    continue;
                }

                AutomationElementCollection found;
                try
                {
                    found = window.FindAll(TreeScope.Descendants, nameCondition);
                }
                catch (Exception)
                {
                    // UIA 调用失败（provider 无响应 / 元素失效）→ 试下一个窗口。
                    continue;
                }

                foreach (AutomationElement element in found)
                {
                    // 托盘按钮的 UIA 类名形如 SystemTray.NormalButton / SystemTray.AccentButton。
                    // 必须限定在**托盘按钮**上：接管模式的容器窗口标题也叫 ScreenMate，
                    // 只按名字找会定位到那个窗口去（然后浮窗就飞到副屏去了）。
                    if (!element.Current.ClassName.StartsWith(TrayButtonClassPrefix, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var bounds = element.Current.BoundingRectangle;
                    if (bounds.Width <= 0 || bounds.Height <= 0)
                    {
                        continue;
                    }

                    rect = new NativeMethods.RECT
                    {
                        Left = (int)Math.Round(bounds.Left),
                        Top = (int)Math.Round(bounds.Top),
                        Right = (int)Math.Round(bounds.Right),
                        Bottom = (int)Math.Round(bounds.Bottom),
                    };

                    return true;
                }
            }
        }
        catch (Exception)
        {
            // UIA 不可用（会话受限 / 组件缺失）→ 当作「找不到」，上层降级。
        }

        return false;
    }

    /// <summary>
    /// 判断一个顶层窗口类名是不是「托盘相关窗口」。
    ///
    /// <para><b>宁可漏认也不误认</b>：认错了就会去遍历那个窗口的整棵 UIA 子树，
    /// 而子树大小由<em>那个程序</em>决定（本机实测 9.2 秒）→ UI 线程卡死。</para>
    /// </summary>
    private static bool IsTrayWindowClass(string className)
    {
        foreach (var known in KnownTrayWindowClasses)
        {
            if (className.Equals(known, StringComparison.Ordinal))
            {
                return true;
            }
        }

        // 兜底：不同 Windows 版本的溢出区弹层类名不完全一样，但都同时含
        // 「Overflow」与「Tray / Notify / XamlIsland」之一。
        if (!className.Contains("Overflow", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        return className.Contains("Tray", StringComparison.OrdinalIgnoreCase)
            || className.Contains("Notify", StringComparison.OrdinalIgnoreCase)
            || className.Contains("XamlIsland", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// 托盘相关的顶层窗口句柄（任务栏 + 溢出区弹层）。
    ///
    /// <para>用 Win32 枚举而不是 UIA：<c>EnumWindows</c> 是微秒级的，
    /// 而 <c>AutomationElement.RootElement.FindAll(Children)</c> 也要 10ms 上下，
    /// 而且会把第三方窗口一起列出来（再逐个走子树就是那 9 秒的元凶）。</para>
    /// </summary>
    private static List<IntPtr> TrayWindows()
    {
        var result = new List<IntPtr>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }

            var sb = new StringBuilder(256);
            NativeMethods.GetClassName(hwnd, sb, 256);

            if (IsTrayWindowClass(sb.ToString()))
            {
                result.Add(hwnd);
            }

            return true;
        }, IntPtr.Zero);

        return result;
    }

    /// <summary>
    /// 托盘区域（任务栏 + 溢出区弹层）的矩形（物理像素）。
    ///
    /// <para>用来判断「光标是否在托盘附近」：光标不在托盘区域里就不必去找图标，
    /// 也就不会触发 UIA 查询。旧实现按固定 340 像素向上扩任务栏，
    /// 结果溢出区弹层第一排的图标（离任务栏 354 像素）根本不在范围内 → 浮窗永远不弹。</para>
    /// </summary>
    public static IReadOnlyList<NativeMethods.RECT> GetTrayAreas()
    {
        var result = new List<NativeMethods.RECT>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }

            var sb = new StringBuilder(256);
            NativeMethods.GetClassName(hwnd, sb, 256);
            var className = sb.ToString();

            var isTaskbar = className.Equals("Shell_TrayWnd", StringComparison.Ordinal)
                || className.Equals("Shell_SecondaryTrayWnd", StringComparison.Ordinal);
            var isOverflow = !isTaskbar && IsTrayWindowClass(className);

            if ((!isTaskbar && !isOverflow) || !NativeMethods.GetWindowRect(hwnd, out var rect))
            {
                return true;
            }

            result.Add(rect);
            return true;
        }, IntPtr.Zero);

        return result;
    }

    /// <summary>光标是否落在托盘区域（任务栏或溢出区弹层）里。</summary>
    public static bool IsInTrayArea(NativeMethods.POINT cursor)
    {
        foreach (var rect in GetTrayAreas())
        {
            if (cursor.X >= rect.Left && cursor.X <= rect.Right
                && cursor.Y >= rect.Top && cursor.Y <= rect.Bottom)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>托盘信息区的锚点：浮窗底边贴在哪。</summary>
    public enum TrayAnchor
    {
        /// <summary>图标在任务栏可见区 → 底边贴在任务栏顶边上方。</summary>
        Taskbar,

        /// <summary>图标在溢出区浮层面板里 → 底边贴在图标上方（跟系统气泡一样）。</summary>
        OverflowIcon,
    }

    /// <summary>
    /// 浮窗底边的锚点（物理像素）。
    ///
    /// <para><b>为什么分两种</b>（实测 Win11 托盘气泡，2880×1800 @200%）：
    /// <list type="bullet">
    /// <item>图标在**溢出区**（浮层面板里）→ 系统气泡底边 = **图标顶边 − 28 物理 px（14 DIP）**
    /// （实测：图标顶边 1350，气泡底边 1322）；</item>
    /// <item>图标在**任务栏可见区** → 气泡就贴在任务栏顶边上方一点点（≈4 DIP）。</item>
    /// </list>
    /// 可见区的托盘按钮 UIA 矩形是**整条任务栏高度**（96 物理 px），
    /// 所以不能直接拿「图标顶边 − 14 DIP」用（会飘太高）。</para>
    /// </summary>
    public static (TrayAnchor Anchor, int Top) GetAnchor(NativeMethods.RECT iconRect)
    {
        var taskbars = Taskbars();
        var taskbar = NearestTaskbar(taskbars, iconRect);
        if (taskbar is { } bar
            && iconRect.Top >= bar.Top
            && iconRect.Bottom <= bar.Bottom)
        {
            return (TrayAnchor.Taskbar, bar.Top);
        }

        // 溢出区：浮窗底边跟着图标走（图标在面板内部，比面板顶边低一截）。
        return (TrayAnchor.OverflowIcon, iconRect.Top);
    }

    /// <summary>所有任务栏的矩形（多显示器时每块屏都可能有）。</summary>
    private static List<NativeMethods.RECT> Taskbars()
    {
        var result = new List<NativeMethods.RECT>();

        NativeMethods.EnumWindows((hwnd, _) =>
        {
            if (!NativeMethods.IsWindowVisible(hwnd))
            {
                return true;
            }

            var sb = new StringBuilder(256);
            NativeMethods.GetClassName(hwnd, sb, 256);
            if (!string.Equals(sb.ToString(), "Shell_TrayWnd", StringComparison.Ordinal))
            {
                return true;
            }

            if (NativeMethods.GetWindowRect(hwnd, out var rect))
            {
                result.Add(rect);
            }

            return true;
        }, IntPtr.Zero);

        return result;
    }

    /// <summary>离给定矩形最近的那条任务栏（没有任务栏时返回 null）。</summary>
    private static NativeMethods.RECT? NearestTaskbar(List<NativeMethods.RECT> taskbars, NativeMethods.RECT iconRect)
    {
        NativeMethods.RECT? best = null;
        long bestDistance = long.MaxValue;

        foreach (var bar in taskbars)
        {
            var dx = iconRect.Left < bar.Left ? bar.Left - iconRect.Left
                : iconRect.Right > bar.Right ? iconRect.Right - bar.Right
                : 0;
            var dy = iconRect.Top < bar.Top ? bar.Top - iconRect.Top
                : iconRect.Bottom > bar.Bottom ? iconRect.Bottom - bar.Bottom
                : 0;

            var distance = (long)dx * dx + (long)dy * dy;
            if (distance < bestDistance)
            {
                bestDistance = distance;
                best = bar;
            }
        }

        return best;
    }
}
