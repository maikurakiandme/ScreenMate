namespace ScreenMate.Core.Display;

/// <summary>
/// 显示器交互的唯一边界（双引擎解耦，见 docs/design/01-v1-architecture.md）。
/// 业务代码不直接调用 ClipCursor / SetDisplayConfig 等 Win32 显示 API。
/// v1 实现：CompatEngine（光标裁剪 + 置顶容器）；v2：ProEngine（Specialized Display + 合成器）。
/// </summary>
public interface IDisplayEngine
{
    /// <summary>当前环境是否支持该引擎（如 ProEngine 检测系统版本与权限）。</summary>
    bool IsAvailable { get; }

    Task EnterTakeoverAsync(TakeoverContext context, CancellationToken cancellationToken = default);

    Task ExitTakeoverAsync(CancellationToken cancellationToken = default);
}

/// <summary>进入接管时的环境描述。</summary>
public sealed record TakeoverContext(string PrimaryDisplayId, string SecondaryDisplayId);
