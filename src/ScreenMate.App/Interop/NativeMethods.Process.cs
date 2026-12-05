using System;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// Win32 互操作声明（进程与句柄：光标看门狗子进程等主进程退出）。
///
/// <para>按主题拆成多个 partial 文件（2026-12-04）：原来单文件 637 行、63 个 DllImport，
/// 谁都不愿读也难改；拆开后每个主题能单独看。调用点零改动（partial 类，成员仍属同一个类）。</para>
///
/// <para><b>成员上面的注释是资产</b>：结构体布局、参数语义、踩过的坑都写在那里，改之前先读 —— v1.5.1 的三个隐形 bug（ICONINFO / CURSORINFO 布局写错导致光标墨迹从来没读到过）就是没读注释改出来的。</para>
///
/// <para>2026-12-04 同时清掉了 22 个无人引用的声明（鼠标输入代理、DWM 浮窗材质、
/// timeBeginPeriod 等，都是已作废方案的残留）——留着只会被误用。</para>
/// </summary>
internal static partial class NativeMethods
{
    /// <summary>PROCESS_SYNCHRONIZE：只等待句柄，不给别的权限。</summary>
    public const uint PROCESS_SYNCHRONIZE = 0x00100000;

    /// <summary>打开进程（只用于等它退出）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    /// <summary>等待对象（WAIT_OBJECT_0 = 0）。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

    /// <summary>等待结果：对象已 signaled。</summary>
    public const uint WAIT_OBJECT_0 = 0;

    /// <summary>关闭句柄。</summary>
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool CloseHandle(IntPtr hObject);
}
