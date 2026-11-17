using ScreenMate.Core.Display;
using ScreenMate.Core.Takeover;
using ScreenMate.App.Windows;

namespace ScreenMate.App.Hosting;

/// <summary>把 Core 的 ITakeoverSurface 落到 WPF 容器窗口上（所有调用切回 UI 线程）。</summary>
public sealed class ContainerSurface : ITakeoverSurface
{
    private readonly ScreenContainerWindow _window;
    private readonly Func<int> _columnsProvider;

    public ContainerSurface(ScreenContainerWindow window, Func<int> columnsProvider)
    {
        _window = window;
        _columnsProvider = columnsProvider;
    }

    public Task ShowAsync(ScreenRect target, CancellationToken cancellationToken = default)
        => _window.Dispatcher.InvokeAsync(() => _window.ShowOnScreenAsync(target, _columnsProvider())).Task.Unwrap();

    public Task HideAsync(CancellationToken cancellationToken = default)
        => _window.Dispatcher.InvokeAsync(() => _window.HideSurface()).Task;
}
