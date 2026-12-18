using ScreenMate.Core.Settings;

namespace ScreenMate.Content;

/// <summary>
/// 网络壁纸当前状态（给设置页显示；由 <c>NetworkWallpaperCoordinator</c> 维护）。
/// </summary>
/// <param name="Source">当前来源（已归一化）。</param>
/// <param name="Refreshing">是否正在刷新。</param>
/// <param name="LastSuccess">最近一次刷新是否成功。</param>
/// <param name="Count">当前可用的缓存图片数。</param>
/// <param name="LastAttemptLocal">最近一次尝试刷新时间（本地）。</param>
/// <param name="LastSuccessLocal">最近一次刷新成功时间（本地）。</param>
/// <param name="Error">最近一次失败原因（成功时为 null）。</param>
/// <param name="ActiveDirectory">当前正在展示的素材目录（兜底来源时可能不是当前来源）。</param>
public sealed record NetworkWallpaperStatus(
    WallpaperNetworkSource Source,
    bool Refreshing,
    bool LastSuccess,
    int Count,
    DateTime? LastAttemptLocal,
    DateTime? LastSuccessLocal,
    string? Error,
    string? ActiveDirectory)
{
    public static NetworkWallpaperStatus Empty { get; } = new(
        WallpaperNetworkSource.None,
        false,
        false,
        0,
        null,
        null,
        null,
        null);
}
