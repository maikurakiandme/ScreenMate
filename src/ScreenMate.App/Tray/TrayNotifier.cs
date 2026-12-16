using System.Windows.Threading;

namespace ScreenMate.App.Tray;

/// <summary>
/// 托盘气泡的出口（静默启动，2026-12-16）：气泡分两类，出口只有一处。
///
/// <list type="bullet">
/// <item><see cref="Status(string)" />：顺利类状态播报（接管好了 / 副屏接上了 / 托管切换…）——
/// 静默启动（<c>--silent</c>，开机自启）会话里不弹，图标两态已表明状态；</item>
/// <item><see cref="Always(string)" />：问题 / 异常 /「必须有回应」的应答 —— 任何模式都弹。</item>
/// </list>
///
/// <para>新增气泡先想清楚归哪类：分类标准是「用户要不要被打扰」，不是「谁发的」。</para>
/// </summary>
public sealed class TrayNotifier
{
    private readonly Func<TrayIconController?> _tray;
    private readonly Dispatcher _dispatcher;

    public TrayNotifier(Func<TrayIconController?> tray, Dispatcher dispatcher)
    {
        _tray = tray;
        _dispatcher = dispatcher;
    }

    /// <summary>静默启动会话（<c>--silent</c>）：true 时 <see cref="Status(string)" /> 不弹。</summary>
    public bool Silent { get; set; }

    /// <summary>顺利类状态播报（静默启动会话里不弹）。</summary>
    public void Status(string message) => Status("ScreenMate", message);

    public void Status(string title, string message)
    {
        if (!Silent)
        {
            _tray()?.Notify(title, message);
        }
    }

    /// <summary>问题 / 异常 /「必须有回应」的应答（任何模式都弹）。</summary>
    public void Always(string message) => Always("ScreenMate", message);

    public void Always(string title, string message) => _tray()?.Notify(title, message);

    /// <summary>
    /// 后台线程 → UI 线程的问题类提示（托盘是 WinForms 对象，只能在 UI 线程碰）。
    /// 退出过程中调度器可能已经关了 → 那就不提示了，不能因此抛异常。
    /// </summary>
    public void FromBackground(string message)
    {
        try
        {
            if (_dispatcher.HasShutdownStarted || _dispatcher.HasShutdownFinished)
            {
                return;
            }

            _dispatcher.Invoke(() => Always(message));
        }
        catch (Exception)
        {
            // 提示失败不影响主流程。
        }
    }
}
