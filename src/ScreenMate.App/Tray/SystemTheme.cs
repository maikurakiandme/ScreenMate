using System;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ScreenMate.App.Tray;

/// <summary>
/// 系统浅色/深色主题（跟随 Windows 的「个性化 → 颜色 → 模式」）。
///
/// <para>为什么需要：托盘浮窗是自绘的，颜色不会自动跟随系统 → 深色系统下没问题，
/// 用户把系统切到浅色时浮窗还是深色卡片，会显得很突兀。</para>
///
/// <para>实现：读 <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize\AppsUseLightTheme</c>
///（1 = 浅色）；主题切换时 Windows 会发 <c>WM_SETTINGCHANGE</c> / <c>WM_THEMECHANGED</c>，
/// 挂在浮窗的 HWND 上接住即可（只读注册表，不改系统配置）。</para>
/// </summary>
internal static class SystemTheme
{
    private const int WM_SETTINGCHANGE = 0x031A;
    private const int WM_THEMECHANGED = 0x031D;

    private const string PersonalizeKey = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    private const string AppsUseLightTheme = "AppsUseLightTheme";

    /// <summary>当前系统是不是浅色主题。</summary>
    public static bool IsLight { get; private set; } = ReadIsLight();

    /// <summary>主题变了（浅色 ↔ 深色）时触发。</summary>
    public static event Action? Changed;

    /// <summary>接管窗口消息，跟随系统主题切换。</summary>
    public static void Watch(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        var source = System.Windows.Interop.HwndSource.FromHwnd(hwnd);
        source?.AddHook(OnMessage);
    }

    private static IntPtr OnMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg is WM_SETTINGCHANGE or WM_THEMECHANGED)
        {
            var light = ReadIsLight();
            if (light != IsLight)
            {
                IsLight = light;
                Changed?.Invoke();
            }
        }

        return IntPtr.Zero;
    }

    private static bool ReadIsLight()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(PersonalizeKey);
            return key?.GetValue(AppsUseLightTheme) is int value && value != 0;
        }
        catch (Exception)
        {
            // 读不到就按深色处理（Windows 10 的部分版本没有这个值）。
            return false;
        }
    }
}
