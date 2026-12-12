using ScreenMate.Core.Settings;

namespace ScreenMate.Content;

/// <summary>
/// 壁纸内容类型。**只有图片**（单张或文件夹轮播）——
/// 视频与网页壁纸 2026-12-12 按用户要求删除（用不上，还带来一整层 <c><video></c> / <c><iframe></c> 复杂度）。
/// </summary>
public enum WallpaperKind
{
    None,
    Image,
    Folder,
}

/// <summary>
/// 壁纸内容引擎：内容类型 → 引擎映射。
/// 引擎渲染到「内容表面」，与显示器引擎解耦。
/// </summary>
public interface IContentEngine
{
    WallpaperKind Kind { get; }

    /// <summary>开始呈现内容（单图路径 / 目录）。</summary>
    Task StartAsync(WallpaperOptions options, CancellationToken cancellationToken = default);

    Task StopAsync(CancellationToken cancellationToken = default);
}
