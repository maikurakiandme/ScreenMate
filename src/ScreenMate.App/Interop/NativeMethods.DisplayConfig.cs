using System;
using System.Runtime.InteropServices;

namespace ScreenMate.App.Interop;

/// <summary>
/// Win32 互操作声明（CCD = Connecting and Configuring Displays：<c>QueryDisplayConfig</c> /
/// <c>SetDisplayConfig</c>）。
///
/// <para><b>为什么需要它</b>（docs/design/37）：光标碎片的第一性原理是「硬件光标平面在**另一个输出**
/// 上也画了越界的墨迹」。所以根治条件只有一个——<b>让主屏四条边的外侧不属于任何显示器</b>。
/// 做法是把副屏在虚拟桌面上挪到「主屏 + 墨迹余量」之外。34 号文档实测「横向位置改不动」，
/// 但**纵向可以**；而「副屏挪到主屏下方」只需改纵向 → 本文件提供读写这套 API 的能力。</para>
///
/// <para><b>安全边界</b>：<see cref="SetDisplayConfig"/> 传 <see cref="SDC_VALIDATE"/> 时
/// **只校验、不生效**（MSDN 明写）——探针只用这个标志，零系统改动。</para>
///
/// <para><b>结构体布局是资产</b>：全部用 <c>LayoutKind.Sequential</c> 让封送器按 C 的自然对齐算，
/// 不手写偏移（v1.5.1 的 ICONINFO / CURSORINFO 布局写错导致「光标墨迹从来没读到过」就是手写偏移的锅）。
/// <c>DISPLAYCONFIG_MODE_INFO</c> 内部是 union → 只能 <c>LayoutKind.Explicit</c>；
/// 它的真实大小（56 或 64）由 <see cref="Diagnostics.SeamProbe"/> 在运行时**自检**，
/// 用「解析出来的 source 模式位置必须与 <c>EnumDisplayMonitors</c> 的矩形一致」判定 stride。</para>
/// </summary>
internal static partial class NativeMethods
{
    // ---- QueryDisplayConfig 标志 ----

    /// <summary>只返回当前已激活的路径。</summary>
    public const uint QDC_ONLY_ACTIVE_PATHS = 0x00000002;

    /// <summary>返回所有路径（含未激活的）。</summary>
    public const uint QDC_ALL_PATHS = 0x00000001;

    // ---- SetDisplayConfig 标志 ----

    /// <summary>使用调用方给的 path / mode 数组（不按拓扑派生布局）。</summary>
    public const uint SDC_USE_SUPPLIED_DISPLAY_CONFIG = 0x00000020;

    /// <summary>
    /// **只校验、不生效**。探针靠它做「这套布局 Windows 到底认不认」的无副作用判定。
    /// </summary>
    public const uint SDC_VALIDATE = 0x00000040;

    /// <summary>真正应用（**会改显示配置**，需用户授权后才允许走这条路）。</summary>
    public const uint SDC_APPLY = 0x00000080;

    /// <summary>把配置写进数据库（持久化）。</summary>
    public const uint SDC_SAVE_TO_DATABASE = 0x00000200;

    /// <summary>允许 Windows 在必要时调整（分辨率 / 刷新率）以满足布局约束。</summary>
    public const uint SDC_ALLOW_CHANGES = 0x00000400;

    /// <summary>不改动显示设置，仅在当前会话临时生效。</summary>
    public const uint SDC_NO_PERSIST = 0x00000000;

    /// <summary>模式信息类型：source 模式（桌面图像的尺寸与**位置**）。</summary>
    public const uint DISPLAYCONFIG_MODE_INFO_TYPE_SOURCE = 1;

    /// <summary>模式信息类型：target 模式（输出信号时序）。</summary>
    public const uint DISPLAYCONFIG_MODE_INFO_TYPE_TARGET = 2;

    /// <summary>模式信息类型：desktop image（源 → 目标的映射区域）。</summary>
    public const uint DISPLAYCONFIG_MODE_INFO_TYPE_DESKTOP_IMAGE = 3;

    /// <summary>
    /// 回到「数据库里最后一次保存的配置」。
    ///
    /// <para>配合「临时应用（不写数据库）」使用：我们改布局时<b>故意不</b>传
    /// <see cref="SDC_SAVE_TO_DATABASE"/> → 用户原来的布局仍然留在数据库里 →
    /// 还原只需要这一个标志（MSDN：<i>Return from a temporary mode to the last saved
    /// display configuration</i>）。这是「进程崩了也不会把用户的布局弄丢」的兜底。</para>
    /// </summary>
    public const uint SDC_USE_DATABASE_CURRENT =
        SDC_TOPOLOGY_INTERNAL | SDC_TOPOLOGY_CLONE | SDC_TOPOLOGY_EXTEND | SDC_TOPOLOGY_EXTERNAL;

    public const uint SDC_TOPOLOGY_INTERNAL = 0x00000001;
    public const uint SDC_TOPOLOGY_CLONE = 0x00000002;
    public const uint SDC_TOPOLOGY_EXTEND = 0x00000004;
    public const uint SDC_TOPOLOGY_EXTERNAL = 0x00000008;

    [StructLayout(LayoutKind.Sequential)]
    public struct LUID
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_RATIONAL
    {
        public uint Numerator;
        public uint Denominator;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct POINTL
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct RECTL
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_SOURCE_INFO
    {
        public LUID adapterId;

        public uint sourceId;

        /// <summary>低 16 位 = modeInfoArray 里的 source 模式索引。</summary>
        public uint modeInfoIdx;

        public uint statusFlags;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_TARGET_INFO
    {
        public LUID adapterId;
        public uint targetId;

        /// <summary>低 16 位 = desktop image 索引；高 16 位 = target 模式索引。</summary>
        public uint modeInfoIdx;

        public uint outputTechnology;
        public uint rotation;
        public uint scaling;
        public DISPLAYCONFIG_RATIONAL refreshRate;
        public uint scanLineOrdering;
        public uint targetAvailable;
        public uint statusFlags;
    }

    /// <summary>一条路径（source → target）。x64 下 72 字节。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_PATH_INFO
    {
        public DISPLAYCONFIG_PATH_SOURCE_INFO sourceInfo;
        public DISPLAYCONFIG_PATH_TARGET_INFO targetInfo;
    }

    /// <summary>桌面图像（source）的尺寸与**在虚拟桌面上的位置** —— 我们要改的就是 position。</summary>
    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_SOURCE_MODE
    {
        public uint width;
        public uint height;
        public uint pixelFormat;
        public POINTL position;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_VIDEO_SIGNAL_INFO
    {
        public ulong pixelRate;
        public DISPLAYCONFIG_RATIONAL hSyncFreq;
        public DISPLAYCONFIG_RATIONAL vSyncFreq;
        public uint activeSizeCx;
        public uint activeSizeCy;
        public uint totalSizeCx;
        public uint totalSizeCy;
        public uint videoStandard;
        public uint scanLineOrdering;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_TARGET_MODE
    {
        public DISPLAYCONFIG_VIDEO_SIGNAL_INFO targetVideoSignalInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct DISPLAYCONFIG_DESKTOP_IMAGE_INFO
    {
        public POINTL PathSourceSize;
        public RECTL DesktopImageRegion;
    }

    /// <summary>
    /// 模式信息（union）。<c>infoType</c> 决定后面三个字段哪个有效。
    /// union 里有 <c>UINT64</c> → 8 字节对齐 → union 落在偏移 8。
    /// </summary>
    [StructLayout(LayoutKind.Explicit)]
    public struct DISPLAYCONFIG_MODE_INFO
    {
        [FieldOffset(0)]
        public uint infoType;

        [FieldOffset(8)]
        public DISPLAYCONFIG_TARGET_MODE targetMode;

        [FieldOffset(8)]
        public DISPLAYCONFIG_SOURCE_MODE sourceMode;

        [FieldOffset(8)]
        public DISPLAYCONFIG_DESKTOP_IMAGE_INFO desktopImageInfo;
    }

    [DllImport("user32.dll")]
    public static extern int GetDisplayConfigBufferSizes(
        uint flags,
        out uint numPathArrayElements,
        out uint numModeInfoArrayElements);

    [DllImport("user32.dll")]
    public static extern int QueryDisplayConfig(
        uint flags,
        ref uint numPathArrayElements,
        [Out] DISPLAYCONFIG_PATH_INFO[] pathArray,
        ref uint numModeInfoArrayElements,
        [Out] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        IntPtr currentTopologyId);

    [DllImport("user32.dll")]
    public static extern int SetDisplayConfig(
        uint numPathArrayElements,
        [In] DISPLAYCONFIG_PATH_INFO[] pathArray,
        uint numModeInfoArrayElements,
        [In] DISPLAYCONFIG_MODE_INFO[] modeInfoArray,
        uint flags);
}
