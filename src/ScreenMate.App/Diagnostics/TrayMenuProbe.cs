using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using ScreenMate.App.Tray;
using ScreenMate.Core.Display;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Tray;

namespace ScreenMate.App.Diagnostics;

/// <summary>
/// 托盘菜单渲染探针（诊断工具，<c>--tray-menu-probe</c>）。
///
/// <para><b>为什么需要它</b>：菜单是<b>弹层</b>（Popup），只在真机上弹出来才看得见；
/// 而正式实例在跑时，新起的进程会被单实例互斥体挡掉（连菜单都弹不出来）。
/// 这个探针在互斥体之前分流：自己起一个 WPF 应用 → 加载主题资源 → 弹一次菜单 → 停 10 秒 → 退出。
/// 配合截图就能逐像素核对菜单的边框 / 描边 / 圆角 / 图标对齐。</para>
///
/// <para>它走的是<b>真实菜单代码路径</b>（<see cref="FluentTrayMenu" /> + <see cref="TrayMenuBuilder" />），
/// 不是另画一份 —— 否则测出来的和真机不一样。</para>
/// </summary>
internal static class TrayMenuProbe
{
    /// <summary>菜单在屏幕上的停留时间（秒）——够截图用。</summary>
    private const int Seconds = 10;

    /// <summary>跑一遍探针。</summary>
    /// <param name="args">命令行。</param>
    /// <param name="log">日志回调（可空）。</param>
    public static void Run(string[] args, Action<string>? log = null)
    {
        var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };

        // 主题资源按 App.xaml 的同一套顺序加载（度量 → 颜色 → 控件样式 → 菜单样式）。
        var resources = app.Resources;
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Themes/Metrics.xaml", UriKind.Absolute),
        });
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Themes/Tokens.Light.xaml", UriKind.Absolute),
        });
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Themes/Controls.xaml", UriKind.Absolute),
        });
        resources.MergedDictionaries.Add(new ResourceDictionary
        {
            Source = new Uri("pack://application:,,,/Themes/TrayMenu.xaml", UriKind.Absolute),
        });

        var state = new TrayMenuState(
            TakeoverActive: false,
            Scenes: Array.Empty<Scene>(),
            ActiveSceneId: string.Empty,
            Displays: Array.Empty<DisplayInfo>(),
            SelectedDisplayId: string.Empty,
            SimulationEnabled: false,
            HasLayoutEdit: true,
            HasImportPlugin: true,
            HasOpenLogDirectory: true,
            LayoutEditing: false);

        var items = TrayMenuBuilder.Build(state);
        var menu = new FluentTrayMenu(message => log?.Invoke(message));

        // 弹在光标处（跟真实菜单同一条路径：Show → BuildPopup → OpenAt）。
        if (!menu.Show(items, _ => { }))
        {
            log?.Invoke("[tray-menu-probe] 菜单弹出失败。");
        }

        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Seconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            Environment.Exit(0);
        };
        timer.Start();

        app.Run();
    }
}
