namespace ScreenMate.Core.Display;

/// <summary>
/// 开发用拓扑：包装真实拓扑，可注入一块「模拟副屏」。
///
/// 用途：没有外接屏时调试接管链路。主屏仍是真实主屏，副屏换成主屏右侧的一块假屏，
/// 坐标语义与真实副屏一致（容器定位、窗口守卫搬移算法都能按真实几何跑）。
/// 模拟副屏在物理上并不存在，因此容器需要切到窗口化预览模式才能被看见（见 ScreenContainerWindow）。
/// </summary>
public sealed class SimulatedDisplayTopology : IDisplayTopology
{
    /// <summary>模拟副屏默认分辨率（物理像素）。</summary>
    public const int DefaultWidth = 1920;

    /// <summary>模拟副屏默认分辨率（物理像素）。</summary>
    public const int DefaultHeight = 1080;

    private readonly IDisplayTopology _inner;
    private bool _simulationEnabled;
    private ScreenRect _simulatedSecondary;

    public SimulatedDisplayTopology(IDisplayTopology inner, int width = DefaultWidth, int height = DefaultHeight)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _simulatedSecondary = BuildSimulated(_inner.Primary, width, height);
    }

    /// <summary>是否处于模拟副屏状态。</summary>
    public bool SimulationEnabled => _simulationEnabled;

    /// <summary>模拟副屏矩形（主屏右侧）。</summary>
    public ScreenRect SimulatedSecondary => _simulatedSecondary;

    public ScreenRect Primary => _inner.Primary;

    public IReadOnlyList<ScreenRect> SecondaryScreens => _simulationEnabled
        ? new[] { _simulatedSecondary }
        : _inner.SecondaryScreens;

    public bool HasSecondary => SecondaryScreens.Count > 0;

    public event EventHandler? Changed;

    public void Refresh()
    {
        _inner.Refresh();
        _simulatedSecondary = BuildSimulated(_inner.Primary, _simulatedSecondary.Width, _simulatedSecondary.Height);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>开启/关闭模拟副屏（等价于一次热插拔，会触发 <see cref="Changed" />）。</summary>
    public void SetSimulation(bool enabled)
    {
        if (_simulationEnabled == enabled)
        {
            return;
        }

        _simulationEnabled = enabled;
        _simulatedSecondary = BuildSimulated(_inner.Primary, _simulatedSecondary.Width, _simulatedSecondary.Height);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>模拟副屏贴在主屏右侧，坐标与真实副屏的语义一致。</summary>
    private static ScreenRect BuildSimulated(ScreenRect primary, int width, int height)
        => new(primary.Right, primary.Y, width, height);
}
