using System;
using System.Threading;
using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Startup;

namespace ScreenMate.App.Coordinators;

/// <summary>
/// 启动编排（2026-12-13 从组合根抽出）：单实例互斥体 + 「显示请求」监听。
///
/// <para><b>单实例用「带超时的等待」而不是「构造时判定是不是第一个」</b>：
/// 构造判定有个坑 —— 已有实例正在退出（更新后重启 / 崩溃残留）时，新实例会被判成
/// 「不是第一个」而直接退出，用户看到的就是「点击图标毫无反应」。</para>
///
/// <para><b>绝不静默退出</b>：第二个实例退出前发「显示请求」，让已在运行的实例
/// 给用户一个反应（托盘提示）。</para>
/// </summary>
public sealed class SingleInstanceCoordinator : IDisposable
{
    /// <summary>「把我显示出来」信号事件名：第二个实例用它通知已在运行的实例。</summary>
    public const string ShowRequestEventName = @"Local\ScreenMate.ShowRequest";

    private readonly string _instanceMutexName = @"Local\ScreenMate.SingleInstance";

    /// <summary>等互斥体的时长：已有实例正在退出时，等一下就能接管，不必让用户重试。</summary>
    private static readonly TimeSpan InstanceMutexWait = TimeSpan.FromSeconds(3);

    private readonly IAppLog? _log;
    private readonly Action<string> _notify;
    private Mutex? _instanceMutex;
    private EventWaitHandle? _showRequestEvent;
    private Thread? _showRequestThread;

    /// <param name="log">日志（入口阶段的日志即可）。</param>
    /// <param name="notify">托盘提示（显示请求到达时给用户一个反应）。</param>
    public SingleInstanceCoordinator(IAppLog? log, Action<string> notify)
    {
        _log = log;
        _notify = notify ?? throw new ArgumentNullException(nameof(notify));
    }

    /// <summary>
    /// 主实例：抢单实例互斥体。抢到返回 true（继续启动）；
    /// 已有实例在跑返回 false（走 <see cref="HandOffToRunningInstance"/> 交接待办后退出）。
    /// </summary>
    public bool TryAcquire()
    {
        _instanceMutex = new Mutex(false, _instanceMutexName);
        try
        {
            return _instanceMutex.WaitOne(InstanceMutexWait);
        }
        catch (AbandonedMutexException)
        {
            // 持有者进程崩了(mutex 没人释放)：所有权已经转给我们，直接接管。
            return true;
        }
    }

    /// <summary>
    /// 第二个实例退出前的交接：记日志、把双击待装的插件包转交给主实例、发「显示请求」。
    /// </summary>
    public static void HandOffToRunningInstance(string[] args, IAppLog? log)
    {
        log?.Info("检测到已有实例在运行，本次启动退出。");

        // 双击 .ScreenMate 装插件：转交给主实例装（单写者，避免两个进程并发写插件目录）。
        var pendingInstall = CommandLineOptions.Parse(args).InstallPlugin;
        if (!string.IsNullOrWhiteSpace(pendingInstall))
        {
            PluginInstallCoordinator.Forward(pendingInstall, new AppPaths());
        }

        RequestShow();
    }

    /// <summary>
    /// 主实例：启动「显示请求」监听：第二个实例发信号时，给用户一个反应。
    /// </summary>
    /// <param name="marshalToUi">回调进 UI 线程的编排（托盘是 WinForms 对象，只能在 UI 线程碰）。</param>
    public void StartListener(Action<Action> marshalToUi)
    {
        try
        {
            _showRequestEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowRequestEventName);
            _showRequestThread = new Thread(() =>
            {
                var handle = _showRequestEvent;
                while (handle is not null)
                {
                    try
                    {
                        if (!handle.WaitOne(TimeSpan.FromSeconds(1)))
                        {
                            continue;
                        }
                    }
                    catch (ObjectDisposedException)
                    {
                        return;
                    }

                    marshalToUi(() =>
                    {
                        _log?.Info("收到第二个实例的「显示请求」→ 托盘提示已在运行。");
                        _notify("已经开着 —— 托盘图标就是我。");
                    });
                }
            })
            {
                IsBackground = true,
                Name = "ScreenMate.ShowRequest",
            };
            _showRequestThread.Start();
        }
        catch (Exception ex)
        {
            _log?.Error("显示请求监听启动失败（不影响主功能）。", ex);
        }
    }

    /// <summary>第二个实例：通知已在运行的实例「把我显示出来」。</summary>
    public static void RequestShow()
    {
        try
        {
            if (EventWaitHandle.TryOpenExisting(ShowRequestEventName, out var handle))
            {
                using (handle)
                {
                    handle.Set();
                }
            }
        }
        catch (Exception)
        {
            // 通知失败无所谓：本次实例照样退出。
        }
    }

    public void Dispose()
    {
        _showRequestEvent?.Dispose();
        _instanceMutex?.Dispose();
    }
}
