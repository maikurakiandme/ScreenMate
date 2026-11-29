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

    /// <summary>默认摆位：主屏右侧。</summary>
    public const string DefaultSide = "right";

    /// <summary>全部合法摆位（含四角斜接，用来验证「只碰一个角」的接缝几何）。</summary>
    public static readonly IReadOnlyList<string> Sides = new[]
    {
        "right", "left", "top", "bottom",
        "topright", "topleft", "bottomright", "bottomleft",
    };

    /// <summary>摆位名是否合法（未知摆位回退 <see cref="DefaultSide" />）。</summary>
    public static bool IsValidSide(string? side)
        => side is not null && Sides.Contains(side.ToLowerInvariant());

    private readonly IDisplayTopology _inner;
    private readonly int _width;
    private readonly int _height;
    private bool _simulationEnabled;
    private int _screenCount = 1;
    private string _side = DefaultSide;
    private List<ScreenRect> _simulatedSecondary = new();

    public SimulatedDisplayTopology(IDisplayTopology inner, int width = DefaultWidth, int height = DefaultHeight)
    {
        _inner = inner ?? throw new ArgumentNullException(nameof(inner));
        _width = width;
        _height = height;
        _simulatedSecondary = BuildSimulated(_inner.Primary, width, height, 1, DefaultSide);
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
    /// <param name="enabled">开 / 关。</param>
    /// <param name="screenCount">模拟副屏数量。</param>
    /// <param name="side">摆位（<see cref="Sides" />；未知值回退 <see cref="DefaultSide" />）。</param>
    public void SetSimulation(bool enabled, int screenCount = 1, string side = DefaultSide)
    {
        var count = Math.Max(1, screenCount);
        var normalized = IsValidSide(side) ? side.ToLowerInvariant() : DefaultSide;
        if (_simulationEnabled == enabled && _screenCount == count && _side == normalized)
        {
            return;
        }

        _simulationEnabled = enabled;
        _screenCount = count;
        _side = normalized;
        RebuildSimulated();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void RebuildSimulated()
        => _simulatedSecondary = BuildSimulated(
            _inner.Primary,
            _width,
            _height,
            _screenCount,
            _side);

    /// <summary>
    /// 模拟副屏贴在主屏指定摆位（坐标与真实副屏的语义一致）。
    /// 四角摆位（topright 等）只碰主屏一个角——验证「副屏斜着摆在角落」的接缝几何。
    /// </summary>
    private static List<ScreenRect> BuildSimulated(ScreenRect primary, int width, int height, int count, string side)
    {
        var screens = new List<ScreenRect>(count);
        for (var i = 0; i < count; i++)
        {
            screens.Add(side.ToLowerInvariant() switch
            {
                "left" => new ScreenRect(primary.X - ((i + 1) * width), primary.Y, width, height),
                "top" => new ScreenRect(primary.X + (i * width), primary.Y - height, width, height),
                "bottom" => new ScreenRect(primary.X + (i * width), primary.Bottom, width, height),
                "topright" => new ScreenRect(primary.Right + (i * width), primary.Y - height, width, height),
                "topleft" => new ScreenRect(primary.X - ((i + 1) * width), primary.Y - height, width, height),
                "bottomright" => new ScreenRect(primary.Right + (i * width), primary.Bottom, width, height),
                "bottomleft" => new ScreenRect(primary.X - ((i + 1) * width), primary.Bottom, width, height),
                _ => new ScreenRect(primary.Right + (i * width), primary.Y, width, height),
            });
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
