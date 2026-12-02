using ScreenMate.Core.Diagnostics;
using Xunit;

namespace ScreenMate.Core.Tests;

public sealed class RenderFailureClassifierTests
{
    private const string HwndTargetStack =
        "   at System.Windows.Interop.HwndTarget.UpdateWindowSettings(Boolean enableRenderTarget, Nullable`1 channelSet)\n"
        + "   at System.Windows.Interop.HwndTarget.OnShowWindow(Boolean enableRenderTarget)\n"
        + "   at System.Windows.Interop.HwndTarget.HandleMessage(WindowMessage msg, IntPtr wparam, IntPtr lparam)";

    [Fact]
    public void 典型事故_OutOfMemory从HwndTarget抛出_判为渲染目标死()
    {
        var result = RenderFailureClassifier.IsRenderTargetFailure(
            typeof(OutOfMemoryException),
            unchecked((int)0x8007000E),
            HwndTargetStack,
            "Insufficient memory to continue the execution of the program.");

        Assert.True(result);
    }

    [Fact]
    public void 从DUCE抛出的OutOfMemory_同样判为渲染目标死()
    {
        var result = RenderFailureClassifier.IsRenderTargetFailure(
            typeof(OutOfMemoryException),
            unchecked((int)0x8007000E),
            "   at System.Windows.Media.Composition.DUCE.Channel.SyncFlush()",
            "Insufficient memory to continue the execution of the program.");

        Assert.True(result);
    }

    [Fact]
    public void 真缺内存的OutOfMemory_不算渲染目标死()
    {
        var result = RenderFailureClassifier.IsRenderTargetFailure(
            typeof(OutOfMemoryException),
            unchecked((int)0x8007000E),
            "   at ScreenMate.Plugins.PluginLoader.Load()",
            "Insufficient memory to continue the execution of the program.");

        Assert.False(result);
    }

    [Fact]
    public void UCEERR_RENDERTHREADFAILURE_判为渲染目标死()
    {
        var result = RenderFailureClassifier.IsRenderTargetFailure(
            typeof(System.Runtime.InteropServices.COMException),
            unchecked((int)0x88980406),
            "   at MS.Internal.HRESULT.Check(Int32 hr)",
            "UCEERR_RENDERTHREADFAILURE");

        Assert.True(result);
    }

    [Fact]
    public void 渲染线程未指定错误_判为渲染目标死()
    {
        var result = RenderFailureClassifier.IsRenderTargetFailure(
            typeof(InvalidOperationException),
            unchecked((int)0x88980405),
            "   at System.Windows.Media.Composition.DUCE.Channel.SyncFlush()",
            "An unspecified error occurred on the render thread.");

        Assert.True(result);
    }

    [Fact]
    public void 无关异常_不算()
    {
        Assert.False(RenderFailureClassifier.IsRenderTargetFailure(
            typeof(InvalidOperationException), 0, "   at ScreenMate.App.Tray.TrayIconController.Run()", "坏数据"));

        Assert.False(RenderFailureClassifier.IsRenderTargetFailure(
            typeof(NullReferenceException), 0, null, null));
    }

    [Fact]
    public void 便捷重载_能接住真实的异常对象()
    {
        Exception thrown;
        try
        {
            // 直接构造（没抛过）→ 堆栈为空 → 不该误判。
            thrown = new OutOfMemoryException("Insufficient memory to continue the execution of the program.");
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        Assert.False(RenderFailureClassifier.IsRenderTargetFailure(thrown));
    }
}
