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
/// <para>代价：一次全桌面 UIA 查找约 30ms → 只在光标靠近托盘时才查（见 <see cref="IsNearTaskbar"/>），
/// 且结果缓存 2 秒。</para>
/// </summary>
internal static class TrayIconLocator
{
    /// <summary>托盘图标的 UIA 名称（= 可执行文件的产品名；托盘提示文字为空时 shell 用它）。</summary>
    public const string IconName = "ScreenMate";

    /// <summary>托盘按钮的 UIA 类名前缀（可见区与溢出区都是 SystemTray.*）——用来排除同名窗口。</summary>
    private const string TrayButtonClassPrefix = "SystemTray";

    /// <summary>弹出窗（溢出区）在任务栏上方的高度上限（像素）—— 用来判断光标是否「靠近托盘」。</summary>
    private const int OverflowHeight = 340;

    /// <summary>
    /// 找托盘里 ScreenMate 图标的矩形（物理像素）。找不到返回 false。
    /// </summary>
    public static bool TryGetIconRect(out NativeMethods.RECT rect)
    {
        rect = default;

        try
        {
            // 必须限定在**托盘按钮**上：接管模式的容器窗口标题也叫 ScreenMate，
            // 只按名字找会定位到那个窗口去（然后浮窗就飞到副屏去了）。
            var nameCondition = new PropertyCondition(AutomationElement.NameProperty, IconName);
            var root = AutomationElement.RootElement;

            foreach (AutomationElement window in root.FindAll(TreeScope.Children, Condition.TrueCondition))
            {
                foreach (AutomationElement element in window.FindAll(TreeScope.Descendants, nameCondition))
                {
                    // 托盘按钮的 UIA 类名形如 SystemTray.NormalButton / SystemTray.AccentButton。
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

    /// <summary>光标是否在托盘附近（任务栏本身，或任务栏外侧的溢出弹出窗区域）。</summary>
    public static bool IsNearTaskbar(NativeMethods.POINT cursor)
    {
        // 多显示器时每块屏都可能有任务栏 → 逐个判。
        foreach (var rect in Taskbars())
        {
            if (IsInsideTaskbarArea(cursor, rect))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>光标是否落在某条任务栏（或它上方的溢出弹出窗区域）里。</summary>
    private static bool IsInsideTaskbarArea(NativeMethods.POINT cursor, NativeMethods.RECT rect)
    {
        // 溢出弹出窗总是开在任务栏**背离屏幕中心**的那一侧 → 按任务栏朝向决定往哪扩。
        var screen = ScreenBounds();
        var horizontal = (rect.Bottom - rect.Top) <= (rect.Right - rect.Left);
        var expandX = 0;
        var expandY = 0;

        if (horizontal)
        {
            // 任务栏在下方 → 往上扩；在上方 → 往下扩。
            expandY = rect.Top >= (screen.Top + screen.Bottom) / 2 ? -OverflowHeight : OverflowHeight;
        }
        else
        {
            // 任务栏在右侧 → 往左扩；在左侧 → 往右扩。
            expandX = rect.Left >= (screen.Left + screen.Right) / 2 ? -OverflowHeight : OverflowHeight;
        }

        var left = rect.Left + Math.Min(0, expandX);
        var right = rect.Right + Math.Max(0, expandX);
        var top = rect.Top + Math.Min(0, expandY);
        var bottom = rect.Bottom + Math.Max(0, expandY);

        return cursor.X >= left && cursor.X <= right
            && cursor.Y >= top && cursor.Y <= bottom;
    }

    /// <summary>虚拟屏幕范围（物理像素）。</summary>
    private static NativeMethods.RECT ScreenBounds()
    {
        var width = NativeMethods.GetSystemMetrics(NativeMethods.SM_CXVIRTUALSCREEN);
        var height = NativeMethods.GetSystemMetrics(NativeMethods.SM_CYVIRTUALSCREEN);
        var left = NativeMethods.GetSystemMetrics(NativeMethods.SM_XVIRTUALSCREEN);
        var top = NativeMethods.GetSystemMetrics(NativeMethods.SM_YVIRTUALSCREEN);

        return new NativeMethods.RECT
        {
            Left = left,
            Top = top,
            Right = left + width,
            Bottom = top + height,
        };
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr FindWindow(string? className, string? windowName);
}
