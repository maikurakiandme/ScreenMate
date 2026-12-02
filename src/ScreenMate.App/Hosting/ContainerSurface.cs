using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;
using ScreenMate.App.Windows;

namespace ScreenMate.App.Hosting;

/// <summary>
/// 把 Core 的 ITakeoverSurface 落到 WPF 容器窗口上（所有调用切回 UI 线程）。
///
/// <para>窗口经 <see cref="Func{ScreenContainerWindow}" /> 取而不是构造时定死：
/// 渲染目标死掉后（docs/design/26）要**换一个新窗口**恢复，Surface 不该抱着旧窗口不放。</para>
/// </summary>
public sealed class ContainerSurface : ITakeoverSurface
{
    private readonly Func<ScreenContainerWindow> _window;
    private readonly Func<int> _columnsProvider;
    private readonly Func<string?> _wallpaperFolderProvider;

    public ContainerSurface(
        Func<ScreenContainerWindow> window,
        Func<int> columnsProvider,
        Func<string?> wallpaperFolderProvider)
    {
        _window = window;
        _columnsProvider = columnsProvider;
        _wallpaperFolderProvider = wallpaperFolderProvider;
    }

    public Task ShowAsync(ScreenRect target, CancellationToken cancellationToken = default)
    {
        var window = _window();
        return window.Dispatcher
            .InvokeAsync(() => window.ShowOnScreenAsync(target, _columnsProvider(), _wallpaperFolderProvider()))
            .Task.Unwrap();
    }

    public Task HideAsync(CancellationToken cancellationToken = default)
    {
        var window = _window();
        return window.Dispatcher.InvokeAsync(() => window.HideSurface()).Task;
    }
}
