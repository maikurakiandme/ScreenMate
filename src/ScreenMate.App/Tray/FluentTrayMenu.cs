using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using ScreenMate.App.Themes;
using ScreenMate.Core.Tray;

// 同名冲突：Core 的菜单项模型 vs App 的菜单行控件 —— 用别名区分。
using CoreMenuItem = ScreenMate.Core.Tray.TrayMenuItem;
using CoreMenuKind = ScreenMate.Core.Tray.TrayMenuItemKind;

namespace ScreenMate.App.Tray;

/// <summary>
/// Fluent 托盘菜单（WPF）：在鼠标位置弹出的圆角菜单，支持子菜单、勾选态、键盘导航与官方动效。
///
/// <para><b>为什么不再只用 WinForms 的 ToolStrip</b>：ToolStrip 拿不到圆角与阴影，
/// 观感是「主题化的 Win10 菜单」。这里是宿主 chrome 的最后一块非 Fluent 表面（docs/design/40 §七）。</para>
///
/// <para><b>历史教训逐条防护</b>（自绘浮窗在 v1.7.1→v1.8.3 连续出过四类事故）：
/// <list type="bullet">
/// <item>菜单被遮：弹层用 <c>HWND_TOPMOST</c> 定位，不依赖 z 序运气；</item>
/// <item>渲染目标白板 / GDI 泄漏：全程不碰 GDI（不 <c>GetHicon</c>、不建位图），
///   阴影用 WPF 的 <c>DropShadowEffect</c>，句柄由 WPF 管；</item>
/// <item>UIA 定位卡死 9–20 秒：本类**不做任何 UIA 查询**，定位只用 Win32 的光标与屏幕矩形；</item>
/// <item>定位 / DPI：弹层先量好尺寸，再用 <c>SetWindowPos</c> 按**物理像素**落位
///   （WPF 的 Left/Top 是设备无关单位，跨屏会错位）。</item>
/// </list></para>
///
/// <para>任何一步抛异常都返回 false，调用方回退到 WinForms 菜单（设置里也有开关）。</para>
/// </summary>
public sealed class FluentTrayMenu
{
    private const int SWP_NOSIZE = 0x0001;
    private const int SWP_SHOWWINDOW = 0x0040;
    private const int SWP_NOACTIVATE = 0x0010;
    private static readonly IntPtr HWND_TOPMOST = new(-1);

    private readonly Action<string>? _log;
    private readonly List<Popup> _open = new();
    private DispatcherTimer? _submenuTimer;

    /// <summary>正在显示的菜单（含子菜单）。</summary>
    public bool IsOpen => _open.Count > 0;

    /// <param name="log">日志（诊断用）。</param>
    public FluentTrayMenu(Action<string>? log = null) => _log = log;

    /// <summary>在鼠标位置弹出菜单。</summary>
    /// <param name="items">菜单项（<see cref="TrayMenuBuilder" /> 的输出）。</param>
    /// <param name="onInvoke">点了某项（按 id 回调）。</param>
    /// <returns>成功弹出返回 true；失败返回 false（调用方应回退到 WinForms 菜单）。</returns>
    public bool Show(IReadOnlyList<CoreMenuItem> items, Action<string> onInvoke)
    {
        try
        {
            CloseAll();
            GetCursorPos(out var cursor);
            var popup = BuildPopup(items, onInvoke, isRoot: true);
            OpenAt(popup, cursor.X, cursor.Y, placeAbove: false);
            return true;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"Fluent 托盘菜单弹出失败：{ex.Message}");
            CloseAll();
            return false;
        }
    }

    /// <summary>关掉所有弹层（含子菜单）。</summary>
    public void CloseAll()
    {
        _submenuTimer?.Stop();
        _submenuTimer = null;

        foreach (var popup in _open.ToList())
        {
            try
            {
                popup.IsOpen = false;
            }
            catch (Exception)
            {
                // 关闭失败不影响其它弹层。
            }
        }

        _open.Clear();
    }

    // ---- 构建 -------------------------------------------------------------------

    private Popup BuildPopup(IReadOnlyList<CoreMenuItem> items, Action<string> onInvoke, bool isRoot)
    {
        var panel = new StackPanel();
        panel.SetResourceReference(FrameworkElement.MinWidthProperty, "TrayMenuMinWidthValue");

        var rows = new List<TrayMenuItem>();
        var menu = new MenuState(rows, onInvoke) { Owner = this };

        foreach (var item in items)
        {
            if (item.Kind == CoreMenuKind.Separator)
            {
                var separator = new Border();
                separator.SetResourceReference(FrameworkElement.StyleProperty, "TrayMenuSeparatorStyle");
                panel.Children.Add(separator);
                continue;
            }

            var row = new TrayMenuItem
            {
                Text = item.Text,
                Glyph = item.Glyph,
                IsChecked = item.IsChecked,
                CheckboxStyle = item.CheckboxStyle,
                IsEnabled = item.IsEnabled,
                HasSubmenu = item.Kind == CoreMenuKind.Submenu,
                Tag = item,
            };

            row.MouseEnter += (_, _) => menu.Highlight(row, openSubmenu: true);
            row.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                menu.Activate(row);
            };

            rows.Add(row);
            panel.Children.Add(row);
        }

        var root = new Border();
        root.SetResourceReference(FrameworkElement.StyleProperty, "TrayMenuPanelStyle");
        root.Child = panel;
        root.Focusable = true;

        // 浮层阴影（官方 shadow16 的单层近似；颜色走 token）。
        root.Effect = new DropShadowEffect
        {
            BlurRadius = 16,
            ShadowDepth = 4,
            Direction = 270,
            Opacity = 0.2,
            Color = ResolveShadowColor(),
        };

        root.PreviewKeyDown += (_, e) => menu.OnKey(e);

        var popup = new Popup
        {
            AllowsTransparency = true,
            StaysOpen = false,
            Placement = PlacementMode.Absolute,
            HorizontalOffset = 0,
            VerticalOffset = 0,
            PopupAnimation = PopupAnimation.None,
            Child = root,
        };

        popup.Closed += (_, _) =>
        {
            _open.Remove(popup);
            if (isRoot)
            {
                CloseAll();
            }
        };

        _open.Add(popup);
        menu.Popup = popup;
        return popup;
    }

    private static Color ResolveShadowColor()
    {
        if (Application.Current?.TryFindResource("ShadowColor") is Color color)
        {
            return color;
        }

        return Colors.Black;
    }

    // ---- 定位（物理像素）--------------------------------------------------------

    private void OpenAt(Popup popup, int x, int y, bool placeAbove)
    {
        if (popup.Child is not FrameworkElement root)
        {
            throw new InvalidOperationException("菜单没有内容。");
        }

        // 先量尺寸（不依赖弹层是否已显示），再打开 → 用 Win32 按物理像素落位。
        root.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        root.Arrange(new Rect(root.DesiredSize));
        root.UpdateLayout();

        popup.IsOpen = true;
        popup.UpdateLayout();

        // 先把弹层挪到屏幕外，避免它在最终位置确定前闪一下（随后按真实矩形重新落位）。
        SetWindowPos(PresentationSource.FromVisual(root) is HwndSource opened ? opened.Handle : IntPtr.Zero,
            HWND_TOPMOST, -32000, -32000, 0, 0, SWP_NOSIZE | SWP_NOACTIVATE);

        if (PresentationSource.FromVisual(root) is not HwndSource source)
        {
            popup.IsOpen = false;
            throw new InvalidOperationException("菜单弹层没有窗口句柄。");
        }

        // 尺寸以**弹层窗口的真实矩形**为准（自己按 DesiredSize × DPI 算会偏小 → 翻转判断失效 → 菜单被屏幕底边切掉；
        // 2026-12-10 实测踩到）。
        if (!GetWindowRect(source.Handle, out var windowRect))
        {
            popup.IsOpen = false;
            throw new InvalidOperationException("读不到菜单窗口矩形。");
        }

        var width = windowRect.Right - windowRect.Left;
        var height = windowRect.Bottom - windowRect.Top;

        var work = GetWorkArea(new POINT { X = x, Y = y });

        var left = x;
        var top = placeAbove ? y - height : y;

        if (left + width > work.Right)
        {
            left = Math.Max(work.Left, x - width);
        }

        if (top + height > work.Bottom)
        {
            top = Math.Max(work.Top, y - height);
        }

        left = Math.Max(work.Left, left);
        top = Math.Max(work.Top, top);

        _log?.Invoke($"[托盘菜单] 定位：光标=({x},{y}) 窗口={width}x{height} "
            + $"工作区=({work.Left},{work.Top})-({work.Right},{work.Bottom}) → ({left},{top})");

        SetWindowPos(source.Handle, HWND_TOPMOST, left, top, 0, 0, SWP_NOSIZE | SWP_SHOWWINDOW);
        SetForegroundWindow(source.Handle);
        Keyboard.Focus(root);

        // 进场：官方 durationFast 淡入（基础 Opacity 是 1，动画没跑也看得见）。
        var fade = new DoubleAnimation(0, 1, Motion.DurationOf("DurationFast"))
        {
            FillBehavior = FillBehavior.Stop,
            EasingFunction = Motion.EasingOf("EasingStandard"),
        };
        root.BeginAnimation(UIElement.OpacityProperty, fade);
    }

    private static RECT GetWorkArea(POINT point)
    {
        var monitor = MonitorFromPoint(point, MONITOR_DEFAULTTONEAREST);
        var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };

        if (monitor == IntPtr.Zero || !GetMonitorInfo(monitor, ref info))
        {
            // 兜底：用虚拟桌面（拿不到就当左上角很大的区域）。
            return new RECT { Left = 0, Top = 0, Right = 32767, Bottom = 32767 };
        }

        return info.rcWork;
    }

    // ---- 一层菜单的交互状态 ------------------------------------------------------

    private sealed class MenuState
    {
        private readonly List<TrayMenuItem> _rows;
        private readonly Action<string> _onInvoke;
        private DispatcherTimer? _timer;
        private int _index = -1;

        public MenuState(List<TrayMenuItem> rows, Action<string> onInvoke)
        {
            _rows = rows;
            _onInvoke = onInvoke;
        }

        public Popup? Popup { get; set; }

        public void Highlight(TrayMenuItem row, bool openSubmenu)
        {
            foreach (var other in _rows)
            {
                other.IsHighlighted = ReferenceEquals(other, row);
            }

            _index = _rows.IndexOf(row);

            _timer?.Stop();
            _timer = null;

            if (openSubmenu && row.HasSubmenu && row.Tag is CoreMenuItem { Children: { } children })
            {
                // 悬停展开子菜单：延迟一点，避免鼠标划过时闪。
                var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
                timer.Tick += (_, _) =>
                {
                    timer.Stop();
                    if (row.IsHighlighted && _index >= 0 && ReferenceEquals(_rows[_index], row))
                    {
                        OpenSubmenu(row, children);
                    }
                };
                _timer = timer;
                timer.Start();
            }
        }

        public void Activate(TrayMenuItem row)
        {
            if (!row.IsEnabled || row.Tag is not CoreMenuItem item)
            {
                return;
            }

            if (item.Kind == CoreMenuKind.Submenu)
            {
                if (item.Children is { } children)
                {
                    OpenSubmenu(row, children);
                }

                return;
            }

            // 先关菜单、**等弹层完全关闭后**再回调（Dispatcher 低优先级）。
            // 以前是「先回调、后关菜单」：弹层还开着时弹模态对话框（导入插件的文件对话框），
            // Win32 会把**当时的活动窗口**（= 弹层 HWND）当对话框的 owner；
            // 对话框一弹出弹层失活自毁，owner 没了 → 对话框跟着被销毁 →「窗口闪退」
            // （2026-12-12 实测）。先关完再回调 = 对话框没有 owner 约束。
            try
            {
                Owner?.CloseAll();
            }
            catch (Exception)
            {
                // 关不掉也不能拦着回调（菜单下次打开会重建）。
            }

            Dispatcher.CurrentDispatcher.BeginInvoke(
                new Action(() =>
                {
                    try
                    {
                        _onInvoke(item.Id);
                    }
                    catch (Exception ex)
                    {
                        // 回调在 Dispatcher 上跑，异常没人接会直接打崩进程 → 自己兜住记日志。
                        Owner?._log?.Invoke($"托盘菜单：{item.Id} 执行失败：{ex.Message}");
                    }
                }),
                DispatcherPriority.Input);
        }

        public void OnKey(KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Down:
                    Move(1);
                    e.Handled = true;
                    break;
                case Key.Up:
                    Move(-1);
                    e.Handled = true;
                    break;
                case Key.Home:
                    SetIndex(0);
                    e.Handled = true;
                    break;
                case Key.End:
                    SetIndex(_rows.Count - 1);
                    e.Handled = true;
                    break;
                case Key.Right:
                    if (_index >= 0 && _rows[_index].Tag is CoreMenuItem { Kind: CoreMenuKind.Submenu, Children: { } children })
                    {
                        OpenSubmenu(_rows[_index], children);
                        e.Handled = true;
                    }

                    break;
                case Key.Left:
                    if (Owner is { } owner && owner._open.Count > 1)
                    {
                        // 关掉当前这层子菜单。
                        var popup = Popup;
                        if (popup is not null)
                        {
                            popup.IsOpen = false;
                        }

                        e.Handled = true;
                    }

                    break;
                case Key.Enter:
                case Key.Space:
                    if (_index >= 0)
                    {
                        Activate(_rows[_index]);
                        e.Handled = true;
                    }

                    break;
                case Key.Escape:
                    Owner?.CloseAll();
                    e.Handled = true;
                    break;
            }
        }

        private void Move(int delta) => SetIndex(_index + delta);

        private void SetIndex(int index)
        {
            if (_rows.Count == 0)
            {
                return;
            }

            var next = Math.Clamp(index, 0, _rows.Count - 1);
            Highlight(_rows[next], openSubmenu: false);
        }

        private void OpenSubmenu(TrayMenuItem row, IReadOnlyList<CoreMenuItem> children)
        {
            if (Owner is not { } owner)
            {
                return;
            }

            try
            {
                var popup = owner.BuildPopup(children, _onInvoke, isRoot: false);
                var origin = row.PointToScreen(new Point(row.ActualWidth, 0));
                var dpi = VisualTreeHelper.GetDpi(row);
                var x = (int)(origin.X + 4 * dpi.DpiScaleX);
                var y = (int)(origin.Y - 4 * dpi.DpiScaleY);
                owner.OpenAt(popup, x, y, placeAbove: false);
            }
            catch (Exception ex)
            {
                owner._log?.Invoke($"子菜单弹出失败：{ex.Message}");
            }
        }

        /// <summary>所属的宿主菜单（构建时由 FluentTrayMenu 注入）。</summary>
        public FluentTrayMenu? Owner { get; set; }
    }

    // ---- Win32 ------------------------------------------------------------------

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    private const int MONITOR_DEFAULTTONEAREST = 2;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, int flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, int flags);

    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);
}
