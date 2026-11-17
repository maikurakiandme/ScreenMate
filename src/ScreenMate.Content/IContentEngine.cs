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
/// 引擎渲染到「内容表面」，与显示器引擎解耦；视频壁纸由独立子进程承载
/// （解码管线 Media Foundation vs libmpv 待 spike，设计决议：图片/网页先行、视频紧随）。
/// </summary>
public interface IContentEngine
{
    WallpaperKind Kind { get; }

    /// <summary>开始呈现内容（单图路径 / 目录 / URL）。</summary>
    Task StartAsync(WallpaperOptions options, CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);
}
