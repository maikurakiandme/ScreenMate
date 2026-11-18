using ScreenMate.Core.Settings;

namespace ScreenMate.Content;

/// <summary>内容类型 → 引擎映射的枚举（借 Sucrose/Lively 形态，见 docs/research/02-content-plugins-stack.md）。</summary>
public enum WallpaperKind
{
    None,
    Image,
    Folder,
    Web,
    Video,
}

/// <summary>
/// 壁纸内容引擎：内容类型 → 引擎映射。
/// 引擎渲染到「内容表面」，与显示器引擎解耦；视频壁纸当前为仪表盘页内 &lt;video&gt; 背景层
/// （系统硬解，选型与实测见 docs/research/04-video-decode-pipeline.md）。
/// </summary>
public interface IContentEngine
{
    WallpaperKind Kind { get; }

    /// <summary>开始呈现内容（单图路径 / 目录 / URL）。</summary>
    Task StartAsync(WallpaperOptions options, CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);
}
