using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 系统状态信号（docs/research/10 的「能耗 / 暂停状态机」）：休眠 / 恢复、锁屏 / 解锁、AC / 电池。
///
/// <para><b>为什么不用 Microsoft.Win32.SystemEvents</b>：它不在 WindowsDesktop 共享框架里，
/// 引它要新增依赖（ThemeService 同样理由，见 docs/design/38）→ 用一个隐藏的 <see cref="HwndSource" />
/// 收 <c>WM_POWERBROADCAST</c> / <c>WM_WTSSESSION_CHANGE</c>。</para>
///
/// <para>隐藏窗口必须是工具窗口（<c>WS_EX_TOOLWINDOW</c>），否则任务栏会多一个空白条目。</para>
/// </summary>
public sealed class SystemStateWatcher : IDisposable
{
    private const int WM_POWERBROADCAST = 0x0218;
    private const int WM_WTSSESSION_CHANGE = 0x02B1;
    private const int PBT_APMSUSPEND = 0x0004;
    private const int PBT_APMPOWERSTATUSCHANGE = 0x000A;
    private const int PBT_APMRESUMEAUTOMATIC = 0x0012;
    private const int WTS_CONSOLE_CONNECT = 0x1;
    private const int WTS_CONSOLE_DISCONNECT = 0x2;
    private const int WTS_SESSION_LOCK = 0x7;
    private const int WTS_SESSION_UNLOCK = 0x8;
    private const int NOTIFY_FOR_THIS_SESSION = 0;
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TOOLWINDOW = 0x00000080;

    private readonly HwndSource _source;
    private readonly bool _sessionRegistered;
    private bool _disposed;

    /// <summary>系统挂起（睡眠）→ true，恢复 → false。</summary>
    public event EventHandler<bool>? SuspendedChanged;

    /// <summary>会话锁定 / 控制台断开 → true，解锁 / 连接 → false。</summary>
    public event EventHandler<bool>? SessionLockedChanged;

    /// <summary>电源线变化：true = 电池供电。</summary>
    public event EventHandler<bool>? PowerLineChanged;

    public bool Suspended { get; private set; }

    public bool SessionLocked { get; private set; }

    /// <summary>当前是否电池供电（台式机 / 未知一律 false）。</summary>
    public bool OnBattery { get; private set; }

    public SystemStateWatcher()
    {
        var parameters = new HwndSourceParameters("ScreenMateStateWatcher")
        {
            Width = 0,
            Height = 0,
            PositionX = -32000,
            PositionY = -32000,
        };

        _source = new HwndSource(parameters);
        _source.AddHook(OnWindowMessage);
        SetWindowLongPtr(
            _source.Handle,
            GWL_EXSTYLE,
            new IntPtr(GetWindowLongPtr(_source.Handle, GWL_EXSTYLE).ToInt64() | WS_EX_TOOLWINDOW));

        try
        {
            _sessionRegistered = WTSRegisterSessionNotification(_source.Handle, NOTIFY_FOR_THIS_SESSION);
        }
        catch (Exception)
        {
            // 非交互会话（服务 / 某些远程环境）注册失败：锁屏事件收不到，其余照常。
            _sessionRegistered = false;
        }

        OnBattery = QueryOnBattery();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (_sessionRegistered)
        {
            try
            {
                WTSUnRegisterSessionNotification(_source.Handle);
            }
            catch (Exception)
            {
                // 注销失败不影响退出。
            }
        }

        _source.RemoveHook(OnWindowMessage);
        _source.Dispose();
    }

    private void RefreshPowerLine()
    {
        var onBattery = QueryOnBattery();
        if (onBattery == OnBattery)
        {
            return;
        }

        OnBattery = onBattery;
        PowerLineChanged?.Invoke(this, onBattery);
    }

    private static bool QueryOnBattery()
    {
        try
        {
            if (GetSystemPowerStatus(out var status))
            {
                // ACLineStatus: 0 = 电池供电，1 = 接电源，255 = 未知（台式机）。
                return status.ACLineStatus == 0;
            }
        }
        catch (Exception)
        {
            // 查询失败按台式机处理。
        }

        return false;
    }

    private IntPtr OnWindowMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_POWERBROADCAST)
        {
            var evt = wParam.ToInt32();
            if (evt == PBT_APMSUSPEND && !Suspended)
            {
                Suspended = true;
                SuspendedChanged?.Invoke(this, true);
            }
            else if (evt == PBT_APMRESUMEAUTOMATIC && Suspended)
            {
                Suspended = false;
                SuspendedChanged?.Invoke(this, false);
            }
            else if (evt == PBT_APMPOWERSTATUSCHANGE)
            {
                RefreshPowerLine();
            }
        }
        else if (msg == WM_WTSSESSION_CHANGE)
        {
            var evt = wParam.ToInt32();
            if (evt is WTS_SESSION_LOCK or WTS_CONSOLE_DISCONNECT)
            {
                if (!SessionLocked)
                {
                    SessionLocked = true;
                    SessionLockedChanged?.Invoke(this, true);
                }
            }
            else if (evt is WTS_SESSION_UNLOCK or WTS_CONSOLE_CONNECT)
            {
                if (SessionLocked)
                {
                    SessionLocked = false;
                    SessionLockedChanged?.Invoke(this, false);
                }
            }
        }

        return IntPtr.Zero;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSRegisterSessionNotification(IntPtr hWnd, int dwFlags);

    [DllImport("wtsapi32.dll", SetLastError = true)]
    private static extern bool WTSUnRegisterSessionNotification(IntPtr hWnd);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS status);

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }
}
