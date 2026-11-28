using System.Runtime.InteropServices;
using System.Text;

namespace ScreenMate.Core.Secrets;

/// <summary>
/// DPAPI（Windows 数据保护 API）封装：CryptProtectData / CryptUnprotectData。
/// </summary>
/// <remarks>
/// 为什么用 P/Invoke 而不是 <c>System.Security.Cryptography.ProtectedData</c>：
/// 后者属于 Microsoft.WindowsDesktop.App 框架，而 ScreenMate.Core / ScreenMate.Plugins 是
/// 纯 <c>net10.0-windows</c>（不引用桌面框架），引它就得给 Core 挂上整个桌面框架。
/// 直接 P/Invoke crypt32.dll 没有这个依赖，行为完全一致（CurrentUser 作用域）。
/// （注意：DPAPI 的 CryptProtectData 在 **crypt32.dll**，不在 advapi32.dll。）
/// </remarks>
internal static class SecretProtector
{
    /// <summary>CRYPTPROTECT_UI_FORBIDDEN：不弹 UI（无头/后台调用必须）。</summary>
    private const int CryptProtectUiForbidden = 0x01;

    /// <summary>附加熵：把密文绑定到本应用，避免别的程序拿同一份数据去解。</summary>
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("ScreenMate.PluginSecret.v1");

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int CbData;
        public IntPtr PbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob dataIn,
        string? description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        int flags,
        out DataBlob dataOut);

    [DllImport("crypt32.dll", SetLastError = true)]
    private static extern bool CryptUnprotectData(
        ref DataBlob dataIn,
        IntPtr description,
        ref DataBlob optionalEntropy,
        IntPtr reserved,
        IntPtr promptStruct,
        int flags,
        out DataBlob dataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr memory);

    /// <summary>加密（CurrentUser 作用域：同一 Windows 账户的进程才能解）。</summary>
    public static byte[] Protect(byte[] plain)
    {
        ArgumentNullException.ThrowIfNull(plain);

        var inBlob = default(DataBlob);
        var entropyBlob = default(DataBlob);
        var outBlob = default(DataBlob);

        try
        {
            inBlob = Allocate(plain);
            entropyBlob = Allocate(Entropy);

            if (!CryptProtectData(
                    ref inBlob,
                    null,
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outBlob))
            {
                throw new InvalidOperationException($"DPAPI 加密失败（Win32 {Marshal.GetLastWin32Error()}）。");
            }

            return Copy(outBlob, outBlob.CbData);
        }
        finally
        {
            Free(inBlob);
            Free(entropyBlob);
            Free(outBlob);
        }
    }

    /// <summary>解密；数据被篡改或换了账户时抛异常（不返回半成品）。</summary>
    public static byte[] Unprotect(byte[] cipher)
    {
        ArgumentNullException.ThrowIfNull(cipher);

        var inBlob = default(DataBlob);
        var entropyBlob = default(DataBlob);
        var outBlob = default(DataBlob);

        try
        {
            inBlob = Allocate(cipher);
            entropyBlob = Allocate(Entropy);

            if (!CryptUnprotectData(
                    ref inBlob,
                    IntPtr.Zero,
                    ref entropyBlob,
                    IntPtr.Zero,
                    IntPtr.Zero,
                    CryptProtectUiForbidden,
                    out outBlob))
            {
                throw new InvalidOperationException($"DPAPI 解密失败（Win32 {Marshal.GetLastWin32Error()}）。");
            }

            return Copy(outBlob, outBlob.CbData);
        }
        finally
        {
            Free(inBlob);
            Free(entropyBlob);
            Free(outBlob);
        }
    }

    private static DataBlob Allocate(byte[] data)
    {
        var blob = default(DataBlob);
        if (data.Length == 0)
        {
            return blob;
        }

        blob.CbData = data.Length;
        blob.PbData = Marshal.AllocHGlobal(data.Length);
        Marshal.Copy(data, 0, blob.PbData, data.Length);
        return blob;
    }

    private static byte[] Copy(DataBlob blob, int length)
    {
        if (blob.PbData == IntPtr.Zero || length <= 0)
        {
            return Array.Empty<byte>();
        }

        var result = new byte[length];
        Marshal.Copy(blob.PbData, result, 0, length);
        return result;
    }

    private static void Free(DataBlob blob)
    {
        if (blob.PbData == IntPtr.Zero)
        {
            return;
        }

        Marshal.FreeHGlobal(blob.PbData);
    }
}
