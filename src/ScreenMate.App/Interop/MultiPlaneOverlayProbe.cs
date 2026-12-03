using Microsoft.Win32;

namespace ScreenMate.App.Interop;

/// <summary>
/// 系统「多平面叠加」（MPO, Multi-Plane Overlay）状态探测。
///
/// <para><b>为什么这是本 bug 的根层原因</b>（docs/research/06-cursor-spill-across-monitors.md）：
/// 开着 MPO 时，Windows 把光标画在 GPU 的**硬件叠加平面**（cursor plane）上，
/// 而不是让 DWM 合成进桌面图像。硬件平面**不按输出边界裁剪** → 光标越过主屏右缘时，
/// 副屏的平面会接着画它剩下的部分 → 副屏左缘冒出一只「放大一倍」的箭头碎片
/// （异缩放 + 跨 GPU 交接时更明显）。
///
/// <para>关掉 MPO（<c>OverlayTestMode=5</c>）后，光标回到 DWM 软件合成 →
/// 它就是桌面图像的一部分 → Windows 自己按输出裁剪 → 碎片从根上消失。
/// 这是 NVIDIA 官方与微软支持给出的方案，代价是需要改注册表并重启，且关闭 MPO
/// 可能影响视频/游戏的呈现性能。
///
/// <para>所以应用层做的是：**探测它，然后按它选策略**（「自动」模式，见 CursorBoundaryModes）——
/// MPO 关掉 → 用「精确」模式（热点到边缘，光标由 Windows 自己裁剪）；
/// MPO 开着 → 用「智能」模式（接缝裁剪位图，docs/design/21；2026-11-29 真机验证通过）。
/// </para>
/// </summary>
public static class MultiPlaneOverlayProbe
{
    /// <summary>MPO 被显式关闭时的注册表值（NVIDIA 官方 mpo_disable.reg 就是它）。</summary>
    private const int OverlayDisabledValue = 5;

    /// <summary>
    /// MPO 是否已被禁用。
    /// true = 已禁用（光标由 DWM 软件合成 → 跨屏会被正确裁剪）；
    /// false = 可能仍开启（光标走硬件平面 → 跨屏会溢出）。
    /// </summary>
    public static bool IsDisabled()
    {
        try
        {
            // ① HKLM\SOFTWARE\Microsoft\Windows\Dwm\OverlayTestMode = 5
            using (var dwm = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\Dwm"))
            {
                if (dwm?.GetValue("OverlayTestMode") is int overlayMode && overlayMode == OverlayDisabledValue)
                {
                    return true;
                }
            }

            // ② HKLM\SYSTEM\CurrentControlSet\Control\GraphicsDrivers\DisableOverlays = 1
            //    （更激进的开关，某些 25H2 机器上 OverlayTestMode 会被忽略）
            using (var graphics = Registry.LocalMachine.OpenSubKey(
                       @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers"))
            {
                if (graphics?.GetValue("DisableOverlays") is int disabled && disabled == 1)
                {
                    return true;
                }
            }
        }
        catch (Exception)
        {
            // 读不到就当作「可能开着」→ 走保守策略。
        }

        return false;
    }

    /// <summary>给界面看的一句话说明。</summary>
    public static string Describe()
        => IsDisabled()
            ? "MPO（多平面叠加）已关闭 → 光标由 Windows 软件合成，跨屏会被正确裁剪。"
            : "MPO（多平面叠加）开启中 → 光标走 GPU 硬件平面，跨屏会溢出到旁边的显示器"
              + "（异缩放时会放大）。可选：注册表 HKLM\\SOFTWARE\\Microsoft\\Windows\\Dwm 加 DWORD"
              + " OverlayTestMode=5 后重启（NVIDIA 官方方案，代价是关闭硬件叠加层）。";
}
