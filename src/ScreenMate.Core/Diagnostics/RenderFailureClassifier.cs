namespace ScreenMate.Core.Diagnostics;

/// <summary>
/// 判定「WPF 渲染目标死了」这一类异常——不是真缺内存，而是渲染通道/设备没了。
///
/// <para><b>背景</b>（2026-12-02 真机事故）：<c>System.OutOfMemoryException:
/// Insufficient memory to continue the execution of the program.</c> 从
/// <c>HwndTarget.UpdateWindowSettings</c> / <c>DUCE.Channel.SyncFlush</c> 抛出来，
/// 实际含义是**渲染目标分配/同步失败**（对应 UCEERR_RENDERTHREADFAILURE 一类，
/// dotnet/wpf#128 / #7378 / #3633 / #10192 均为同类）：内存充足、机器不缺内存。
/// 常见触发：GPU 设备重置（驱动更新、睡眠恢复、混合显卡跨 GPU 交接、MPO 相关 DWM 变化）。
/// 这个状态一旦出现，该窗口的**每一条窗口消息**都会再抛一次，
/// 只能靠「换掉窗口（新的 HwndTarget）」恢复。</para>
///
/// <para>判定做成纯函数（异常类型 + HRESULT + 堆栈文本）→ 可单测；
/// 业务侧用 <see cref="IsRenderTargetFailure(Exception)" /> 便捷重载。</para>
/// </summary>
public static class RenderFailureClassifier
{
    /// <summary>UCEERR_RENDERTHREADFAILURE（WPF 渲染线程已死）。</summary>
    private const uint UceRenderThreadFailure = 0x88980406;

    /// <summary>是否是「WPF 渲染目标已死」的异常。</summary>
    public static bool IsRenderTargetFailure(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);

        return IsRenderTargetFailure(
            exception.GetType(),
            exception.HResult,
            exception.StackTrace,
            exception.Message);
    }

    /// <summary>纯判定：异常类型 + HRESULT + 堆栈/消息文本 → 是不是渲染目标死了。</summary>
    /// <param name="exceptionType">异常类型（null 当作未知）。</param>
    /// <param name="hResult">异常的 HResult。</param>
    /// <param name="stackTrace">异常堆栈文本（null 当作空）。</param>
    /// <param name="message">异常消息（null 当作空）。</param>
    public static bool IsRenderTargetFailure(Type? exceptionType, int hResult, string? stackTrace, string? message)
    {
        var stack = stackTrace ?? string.Empty;

        // 典型形态：OutOfMemoryException 从 HwndTarget / DUCE（渲染通道）抛出。
        if (typeof(OutOfMemoryException) == exceptionType
            && (stack.Contains("HwndTarget", StringComparison.Ordinal)
                || stack.Contains("DUCE", StringComparison.Ordinal)))
        {
            return true;
        }

        // 渲染线程失败：COMException(0x88980406) 或 InvalidOperationException 带 render thread 文案。
        if (unchecked((uint)hResult) == UceRenderThreadFailure)
        {
            return true;
        }

        if (typeof(InvalidOperationException) == exceptionType
            && ((message ?? string.Empty).Contains("render thread", StringComparison.OrdinalIgnoreCase)
                || stack.Contains("HwndTarget", StringComparison.Ordinal)))
        {
            return true;
        }

        return false;
    }
}
