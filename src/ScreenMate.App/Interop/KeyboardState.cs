using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>键盘状态查询（GetAsyncKeyState，全局有效，无需钩子）。</summary>
internal static class KeyboardState
{
    public const int VK_SHIFT = 0x10;
    public const int VK_CONTROL = 0x11;
    public const int VK_MENU = 0x12;

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    /// <summary>指定虚拟键当前是否按下。</summary>
    public static bool IsDown(int virtualKey) => (GetAsyncKeyState(virtualKey) & 0x8000) != 0;

    /// <summary>Alt（左右任一）当前是否按下。</summary>
    public static bool IsAltDown => IsDown(VK_MENU);
}
