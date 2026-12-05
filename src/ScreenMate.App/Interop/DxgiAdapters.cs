using System.Runtime.InteropServices;
using ScreenMate.Core.Monitoring;

namespace ScreenMate.App.Interop;

/// <summary>
/// DXGI 适配器枚举：拿到「显卡名字 ↔ LUID ↔ 显存」的对应关系。
///
/// <para>为什么需要它：Windows 的 GPU 性能计数器（<c>\GPU Engine(*)</c>、
/// <c>\GPU Adapter Memory(*)</c>）只带 LUID，不带显卡名字；两者之间唯一的关联键就是 LUID。
/// 不用 DXGI 就只能给出「某块匿名 GPU 的占用率」，没法把它摆到正确的名字下面。</para>
///
/// <para>纯 P/Invoke（dxgi.dll），不引第三方依赖。</para>
/// </summary>
public static class DxgiAdapters
{
    /// <summary>DXGI_ADAPTER_FLAG_SOFTWARE：软件渲染器（WARP / 基本显示驱动），要过滤掉。</summary>
    private const uint DxgiAdapterFlagSoftware = 2;

    /// <summary>枚举所有物理适配器（软件适配器已剔除）。</summary>
    public static IReadOnlyList<GpuAdapterDescriptor> Enumerate()
    {
        var result = new List<GpuAdapterDescriptor>();
        IDXGIFactory1? factory = null;

        try
        {
            var iid = typeof(IDXGIFactory1).GUID;
            if (CreateDXGIFactory1(ref iid, out factory) != 0 || factory is null)
            {
                return result;
            }

            for (uint index = 0; ; index++)
            {
                IDXGIAdapter1? adapter = null;
                try
                {
                    if (factory.EnumAdapters1(index, out adapter) != 0 || adapter is null)
                    {
                        // DXGI_ERROR_NOT_FOUND：枚举完了。
                        break;
                    }

                    if (adapter.GetDesc1(out var desc) != 0)
                    {
                        continue;
                    }

                    if ((desc.Flags & DxgiAdapterFlagSoftware) != 0)
                    {
                        continue;
                    }

                    var luid = new GpuLuid((uint)desc.AdapterLuid.HighPart, desc.AdapterLuid.LowPart);
                    result.Add(new GpuAdapterDescriptor(
                        (int)index,
                        desc.Description ?? string.Empty,
                        GpuVendors.FromVendorId(desc.VendorId),
                        luid,
                        desc.DedicatedVideoMemory,
                        desc.SharedSystemMemory));
                }
                finally
                {
                    if (adapter is not null)
                    {
                        Marshal.ReleaseComObject(adapter);
                    }
                }
            }
        }
        catch (Exception)
        {
            // DXGI 不可用（极老的系统 / 远程会话）→ 返回空列表，插件显示「无显卡数据」。
            return result;
        }
        finally
        {
            if (factory is not null)
            {
                Marshal.ReleaseComObject(factory);
            }
        }

        return result;
    }

    [DllImport("dxgi.dll", CallingConvention = CallingConvention.StdCall)]
    private static extern int CreateDXGIFactory1(ref Guid riid, out IDXGIFactory1 factory);

    /// <summary>IDXGIFactory1 的 vtable 顺序不能改：少一个方法，后面的槽位就全错位。</summary>
    [ComImport]
    [Guid("770aae78-f26f-4dba-a829-253c83d1b387")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIFactory1
    {
        int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);

        int SetPrivateDataInterface(ref Guid name, IntPtr unknown);

        int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);

        int GetParent(ref Guid riid, out IntPtr parent);

        int EnumAdapters(uint adapter, out IntPtr ppAdapter);

        int MakeWindowAssociation(IntPtr windowHandle, uint flags);

        int GetWindowAssociation(out IntPtr windowHandle);

        int CreateSwapChain(IntPtr device, IntPtr desc, IntPtr restrictToOutput, IntPtr constraint, IntPtr ppSwapChain);

        int CreateSoftwareAdapter(IntPtr module, out IntPtr ppAdapter);

        int EnumAdapters1(uint adapter, out IDXGIAdapter1 ppAdapter);
    }

    /// <summary>IDXGIAdapter1 同样继承 IDXGIObject，四个 Object 方法必须占位。</summary>
    [ComImport]
    [Guid("29038f61-3839-4626-91fd-086879011a05")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDXGIAdapter1
    {
        int SetPrivateData(ref Guid name, uint dataSize, IntPtr data);

        int SetPrivateDataInterface(ref Guid name, IntPtr unknown);

        int GetPrivateData(ref Guid name, ref uint dataSize, IntPtr data);

        int GetParent(ref Guid riid, out IntPtr parent);

        int EnumOutputs(uint output, out IntPtr ppOutput);

        int GetDesc(out DxgiAdapterDesc desc);

        int CheckInterfaceSupport(ref Guid guidInterface, out ulong version);

        int GetDesc1(out DxgiAdapterDesc desc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DxgiAdapterDesc
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string? Description;

        public uint VendorId;

        public uint DeviceId;

        public uint SubSysId;

        public uint Revision;

        public ulong DedicatedVideoMemory;

        public ulong DedicatedSystemMemory;

        public ulong SharedSystemMemory;

        public Luid AdapterLuid;

        public uint Flags;
    }

    /// <summary>LUID：<c>{ DWORD LowPart; LONG HighPart; }</c>（注意顺序与打印顺序相反）。</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;

        public int HighPart;
    }
}
