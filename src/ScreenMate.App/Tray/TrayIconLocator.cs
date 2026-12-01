using System;
using System.Runtime.InteropServices;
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

    /// <summary>光标是否在托盘附近（任务栏本身，或任务栏外侧的溢出弹出窗区域）。</summary>
    public static bool IsNearTaskbar(NativeMethods.POINT cursor)
    {
        var taskbar = FindWindow("Shell_TrayWnd", null);
        if (taskbar == IntPtr.Zero)
        {
            return false;
        }

        if (!NativeMethods.GetWindowRect(taskbar, out var rect))
        {
            return false;
        }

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
