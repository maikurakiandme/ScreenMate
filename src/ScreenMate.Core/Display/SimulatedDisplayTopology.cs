namespace ScreenMate.Core.Display;

/// <summary>
/// 开发用拓扑：包装真实拓扑，可注入 N 块「模拟副屏」。
///
/// 用途：没有外接屏时调试接管链路。主屏仍是真实主屏，副屏换成主屏右侧的假屏，
/// 坐标语义与真实副屏一致（容器定位、窗口守卫搬移算法都能按真实几何跑）。
/// 模拟副屏在物理上并不存在，因此容器需要切到窗口化预览模式才能被看见（见 ScreenContainerWindow）。
/// </summary>
public sealed class SimulatedDisplayTopology : IDisplayTopology
{
    /// <summary>模拟副屏默认分辨率（物理像素）。</summary>
    public const int DefaultWidth = 1920;

    /// <summary>模拟副屏默认高度（物理像素）。</summary>
    public const int DefaultHeight = 1080;

    private readonly IDisplayTopology _inner;
    private readonly int _width;
    private readonly int _height;
    private bool _simulationEnabled;
    private int _screenCount = 1;
    private List<ScreenRect> _simulatedSecondary = new();

    public SimulatedDisplayTopology(IDisplayTopology inner, int width = DefaultWidth, int height = DefaultHeight)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _width = width;
        _height = height;
        _simulatedSecondary = BuildSimulated(_inner.Primary, width, height, 1);
    }

    /// <summary>是否处于模拟副屏状态。</summary>
    public bool SimulationEnabled => _simulationEnabled;

    /// <summary>模拟副屏数量（横向并排排在主屏右侧）。</summary>
    public int SimulatedScreenCount => _screenCount;

    /// <summary>第一块模拟副屏（预览窗口用）。</summary>
    public ScreenRect SimulatedSecondary => _simulatedSecondary[0];

    /// <summary>全部模拟副屏。</summary>
    public IReadOnlyList<ScreenRect> SimulatedScreens => _simulatedSecondary;

    public ScreenRect Primary => _inner.Primary;

    public IReadOnlyList<DisplayInfo> Screens => _simulationEnabled
        ? BuildDisplays(_inner.Screens, _simulatedSecondary)
        : _inner.Screens;

    public IReadOnlyList<DisplayInfo> SecondaryScreens => _simulationEnabled
        ? _simulatedSecondary.Select((rect, index) => new DisplayInfo(
            $"SIMULATED-{index + 1}",
            $"模拟副屏 {index + 1}",
            rect,
            IsPrimary: false)).ToList()
        : _inner.SecondaryScreens;

    public bool HasSecondary => SecondaryScreens.Count > 0;

    public event EventHandler? Changed;

    public void Refresh()
    {
        _inner.Refresh();
        RebuildSimulated();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>开启/关闭模拟副屏（等价于一次热插拔，会触发 <see cref="Changed" />）。</summary>
    public void SetSimulation(bool enabled, int screenCount = 1)
    {
        var count = Math.Max(1, screenCount);
        if (_simulationEnabled == enabled && _screenCount == count)
        {
            return;
        }

        _simulationEnabled = enabled;
        _screenCount = count;
        RebuildSimulated();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildSimulated()
        => _simulatedSecondary = BuildSimulated(
            _inner.Primary,
            _width,
            _height,
            _screenCount);

    /// <summary>模拟副屏横向并排贴在主屏右侧，坐标与真实副屏的语义一致。</summary>
    private static List<ScreenRect> BuildSimulated(ScreenRect primary, int width, int height, int count)
    {
        var screens = new List<ScreenRect>(count);
        for (var i = 0; i < count; i++)
        {
            screens.Add(new ScreenRect(primary.Right + (i * width), primary.Y, width, height));
        }

        return screens;
    }

    /// <summary>模拟开启时，用模拟副屏替换真实副屏（主屏保留真实的那块）。</summary>
    private static List<DisplayInfo> BuildDisplays(IReadOnlyList<DisplayInfo> real, IReadOnlyList<ScreenRect> simulated)
    {
        var primary = real.FirstOrDefault(d => d.IsPrimary);
        var list = new List<DisplayInfo>();
        if (primary is not null)
        {
            list.Add(primary);
        }

        for (var i = 0; i < simulated.Count; i++)
        {
            list.Add(new DisplayInfo($"SIMULATED-{i + 1}", $"模拟副屏 {i + 1}", simulated[i], IsPrimary: false));
        }

        return list;
    }
}
