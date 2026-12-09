using System;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// Win32 互操作声明（窗口外观：DWM 材质与圆角）。
///
/// <para>2026-12-04 清理时删过一批「DWM 浮窗材质」声明（那是已作废的托盘浮窗方案的残留）。
/// 现在重新加回来是因为**设置窗口要用 Win11 的 Mica 材质**（docs/design/38 §七）——
/// 这不是同一件事：那次是「自己画浮窗」，这次是「让 DWM 给窗口背后画材质」。</para>
///
/// <para><b>调用约定</b>：<c>DwmSetWindowAttribute</c> 在不支持该属性的系统上会返回
/// <c>E_INVALIDARG</c>（不是抛异常）→ 调用方必须看返回值，失败就降级，
/// 不能假定「调了就有」（docs/design/38 §七：Win10 必须能跑）。</para>
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>DWM 属性：沉浸式深色模式（标题栏与阴影用深色）。</summary>
    public const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

    /// <summary>DWM 属性：窗口圆角偏好。</summary>
    public const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;

    /// <summary>DWM 属性：系统背景材质。</summary>
    public const int DWMWA_SYSTEMBACKDROP_TYPE = 38;

    /// <summary>
    /// 设置窗口属性（DWM）。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="attribute">属性（见上面的常量）。</param>
    /// <param name="value">属性值。</param>
    /// <param name="size">值的字节数（这里都是 4 字节的 int）。</param>
    /// <returns>HRESULT（0 = 成功；<c>E_INVALIDARG</c> = 当前系统不支持该属性）。</returns>
    [DllImport("dwmapi.dll", ExactSpelling = true)]
    public static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    /// <summary>
    /// 设置窗口属性并返回是否成功（失败不抛异常，直接降级）。
    /// </summary>
    /// <param name="hwnd">窗口句柄。</param>
    /// <param name="attribute">属性。</param>
    /// <param name="value">属性值。</param>
    /// <returns>是否成功。</returns>
    public static bool TrySetWindowAttribute(IntPtr hwnd, int attribute, int value)
    {
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        try
        {
            return DwmSetWindowAttribute(hwnd, attribute, ref value, sizeof(int)) == 0;
        }
        catch (Exception)
        {
            // dwmapi.dll 理论上一直在（Vista 起），但仍不能让它把整个设置窗口炸掉。
            return false;
        }
    }
}
