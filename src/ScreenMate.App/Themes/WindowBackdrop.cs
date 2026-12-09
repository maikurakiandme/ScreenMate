using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenMate.App.Interop;
using ScreenMate.Core.Themes;

namespace ScreenMate.App.Themes;

/// <summary>
/// 给窗口套 Win11 材质（Mica）+ 圆角（docs/design/38 §七）。
///
/// <para><b>三条硬约束</b>（都是踩过才知道的）：
/// ① <b>必须看 HRESULT</b>：Win10 上 <c>DwmSetWindowAttribute</c> 对这些属性返回
/// <c>E_INVALIDARG</c>，不是抛异常 —— 不看返回值就会「以为设上了」，表面却没变透明；
/// ② <b>表面变半透明只能在材质真的生效之后做</b>：没有 backdrop 时半透明窗口会露出一片灰底，
/// 比实心难看得多；
/// ③ <b>不能用 AllowsTransparency</b>：分层窗口不支持 DWM backdrop（材质会直接失效）。</para>
///
/// <para>副屏容器窗口**不套材质**：它要压满副屏、盖住壁纸，材质反而会露出壁纸内容。</para>
/// </summary>
public static class WindowBackdrop
{
    /// <summary>材质生效时，表面的不透明度（0.82：透得出材质，又不影响文字对比度）。</summary>
    private const double SurfaceOpacity = 0.82;

    /// <summary>
    /// 给窗口套材质（在窗口句柄创建后自动应用）。
    /// </summary>
    /// <param name="window">目标窗口。</param>
    /// <param name="isDark">当前是不是深色主题（决定标题栏要不要深色）。</param>
    public static void Apply(Window window, Func<bool> isDark)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(isDark);

        window.SourceInitialized += (_, _) =>
        {
            try
            {
                ApplyToHandle(new WindowInteropHelper(window).Handle, isDark(), window);
            }
            catch (Exception)
            {
                // 材质是锦上添花，失败就保持默认外观。
            }
        };
    }

    /// <summary>
    /// 主题切换后刷新标题栏的深浅色（材质本身不用重设）。
    /// </summary>
    /// <param name="window">目标窗口。</param>
    /// <param name="dark">是不是深色主题。</param>
    public static void UpdateDarkMode(Window window, bool dark)
    {
        ArgumentNullException.ThrowIfNull(window);

        try
        {
            var handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero)
            {
                return;
            }

            var value = dark ? 1 : 0;
            NativeMethods.TrySetWindowAttribute(handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, value);
        }
        catch (Exception)
        {
            // 同上：失败不影响功能。
        }
    }

    private static void ApplyToHandle(IntPtr handle, bool dark, Window window)
    {
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var plan = ThemeBackdrop.Plan(Environment.OSVersion.Version.Build, dark);

        // 圆角：Win11 的小圆角（与系统默认一致）。
        if (plan.CornerPreference != ThemeBackdrop.CornerDefault)
        {
            NativeMethods.TrySetWindowAttribute(handle, NativeMethods.DWMWA_WINDOW_CORNER_PREFERENCE, plan.CornerPreference);
        }

        if (plan.UseImmersiveDarkMode)
        {
            NativeMethods.TrySetWindowAttribute(handle, NativeMethods.DWMWA_USE_IMMERSIVE_DARK_MODE, 1);
        }

        if (plan.Kind == WindowBackdropKind.None)
        {
            return;
        }

        // 材质：**失败就保持实心表面**（不半透明）。
        if (!NativeMethods.TrySetWindowAttribute(handle, NativeMethods.DWMWA_SYSTEMBACKDROP_TYPE, plan.DwmBackdropValue))
        {
            return;
        }

        MakeSurfaceTranslucent(window);
    }

    /// <summary>
    /// 把窗口根容器的背景改成半透明 —— 材质要透出来才看得见。
    /// </summary>
    /// <param name="window">目标窗口。</param>
    private static void MakeSurfaceTranslucent(Window window)
    {
        if (window.Content is not Panel panel)
        {
            return;
        }

        if (panel.Background is not SolidColorBrush brush)
        {
            return;
        }

        panel.Background = new SolidColorBrush(brush.Color) { Opacity = SurfaceOpacity };
    }
}
