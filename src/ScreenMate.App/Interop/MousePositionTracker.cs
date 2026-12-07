using System;
using System.Runtime.InteropServices;
using System.Threading;
using ScreenMate.Core.Takeover;

namespace ScreenMate.App.Interop;

/// <summary>
/// 鼠标位置追踪器：<c>WH_MOUSE_LL</c> 钩子只做一件事——记下最近一次鼠标事件的屏幕坐标。
///
/// <para><b>为什么需要它</b>：接缝裁剪（docs/design/21）要按「用户手的真实意图」裁位图，
/// 而 <c>ClipCursor</c> 把热点钳在内缩线上之后，<c>GetCursorPos</c> 只能看到被钳过的位置
/// ——裁剪目标就永远差最后一口气。钩子看到的是事件里的原始坐标，微秒级更新。</para>
///
/// <para><b>钩子必须快</b>：<c>LowLevelHooksTimeout</c> 超时钩子会被系统静默移除。
/// 所以回调里只有两次 <c>Marshal.ReadInt32</c> + 一次 <c>Interlocked.Exchange</c>，
/// 不做任何分配、不碰任何系统调用。</para>
///
/// <para><b>用途二</b>：<see cref="IsInputActive"/> 区分「按住顶线推」与「手离开鼠标」——
/// 取不到原始坐标时，前者才允许裁剪按步加深（否则停在原地的光标会被越裁越秃）。</para>
/// </summary>
public sealed class MousePositionTracker : IRawCursorPosition, IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const uint WM_MOUSEMOVE = 0x0200;

    /// <summary>「最近有输入」的判定窗口（毫秒）。</summary>
    private const int InputActiveWindowMs = 250;

    [UnmanagedFunctionPointer(CallingConvention.Winapi)]
    private delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    /// <summary>打包的最近坐标：(x &lt;&lt; 32) | (y &amp; 0xFFFFFFFF)，0 = 还没有事件。</summary>
    private long _packed;

    private int _lastEventTick = int.MinValue;
    private long _moveEventCount;
    private LowLevelMouseProc? _proc;
    private IntPtr _hook;
    private bool _disposed;
    private readonly Action<string>? _log;

    public MousePositionTracker(Action<string>? log = null) => _log = log;

    /// <summary>安装钩子（UI 线程调用；需要消息循环）。失败时追踪器静默降级（引擎照常工作，只是裁剪慢半拍）。</summary>
    public bool Initialize()
    {
        if (_hook != IntPtr.Zero)
        {
            return true;
        }

        try
        {
            _proc = HookCallback;
            _hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (_hook == IntPtr.Zero)
            {
                _log?.Invoke($"[鼠标追踪] 钩子安装失败 err={Marshal.GetLastWin32Error()}（降级：裁剪按步推进）。");
                return false;
            }

            return true;
        }
        catch (Exception ex)
        {
            _log?.Invoke($"[鼠标追踪] 钩子安装异常：{ex.Message}");
            return false;
        }
    }

    /// <inheritdoc />
    public bool TryGetRawPosition(out int x, out int y)
    {
        x = 0;
        y = 0;
        var packed = Interlocked.Read(ref _packed);
        if (packed == 0)
        {
            return false;
        }

        x = (int)(packed >> 32);
        y = (int)(packed & 0xFFFFFFFF);
        return true;
    }

    /// <inheritdoc />
    public bool IsInputActive
        => _hook != IntPtr.Zero
           && unchecked(Environment.TickCount - _lastEventTick) < InputActiveWindowMs;

    /// <summary>
    /// 累计收到的鼠标移动事件数（只增不减）。
    ///
    /// <para><b>用途</b>（docs/design/37）：光标被裁剪 / 被 Windows 限制在显示器矩形并集内时，
    /// 物理鼠标一动钩子<b>仍会</b>收到事件，但 <c>pt</c> 不变 —— 「事件数在涨、坐标不动」
    /// 就是「用户正顶着边缘往外推」的可靠信号。位置本身看不出推力（坐标被夹住了）。</para>
    /// </summary>
    public long MoveEventCount => Interlocked.Read(ref _moveEventCount);

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == (IntPtr)WM_MOUSEMOVE)
        {
            try
            {
                // MSLLHOOKSTRUCT: { POINT pt; ... } —— 只读前两个 int，不整体封送。
                var x = Marshal.ReadInt32(lParam);
                var y = Marshal.ReadInt32(lParam, 4);
                Interlocked.Exchange(ref _packed, ((long)x << 32) | (uint)y);
                _lastEventTick = Environment.TickCount;
                Interlocked.Increment(ref _moveEventCount);
            }
            catch (Exception)
            {
                // 钩子必须快，不能抛异常。
            }
        }

        return CallNextHookEx(_hook, nCode, wParam, lParam);
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_hook != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hook);
            _hook = IntPtr.Zero;
        }

        _proc = null;
    }
}
