using ScreenMate.Core.Settings;

namespace ScreenMate.Content;

/// <summary>壁纸配置（宿主设置 → 内容层）。</summary>
public sealed record WallpaperOptions(
    string Path,
    int IntervalSeconds,
    WallpaperOrder Order,
    WallpaperFit Fit)
{
    public static WallpaperOptions Empty { get; } = new(string.Empty, 30, WallpaperOrder.Sequential, WallpaperFit.Cover);
}

/// <summary>
/// 图片壁纸素材目录：把「单张图片 / 图片文件夹」统一成一份可轮播的列表。
/// 纯逻辑，不碰 UI 与 WebView2（便于单测）。
/// </summary>
public sealed class ImageWallpaperCatalog
{
    private static readonly string[] ImageExtensions =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff",
    };

    private readonly List<string> _files;
    private readonly WallpaperOrder _order;
    private readonly Random _random = new();
    private int _index = -1;

    public ImageWallpaperCatalog(WallpaperOptions options)
    {
        _order = options.Order;

        var path = options.Path?.Trim() ?? string.Empty;
        if (path.Length == 0)
        {
            Kind = WallpaperKind.None;
            RootFolder = string.Empty;
            _files = new List<string>();
            return;
        }

        if (File.Exists(path))
        {
            Kind = WallpaperKind.Image;
            RootFolder = Path.GetDirectoryName(path) ?? string.Empty;
            _files = new List<string> { path };
            return;
        }

        if (Directory.Exists(path))
        {
            Kind = WallpaperKind.Folder;
            RootFolder = path;
            _files = Directory
                .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .Where(f => ImageExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (_order == WallpaperOrder.Random)
            {
                Shuffle(_files);
            }

            return;
        }

        Kind = WallpaperKind.None;
        RootFolder = string.Empty;
        _files = new List<string>();
    }

    public WallpaperKind Kind { get; }

    /// <summary>素材根目录（虚拟主机映射到它，页面按文件名取图）。</summary>
    public string RootFolder { get; }

    public IReadOnlyList<string> Files => _files;

    public bool HasImages => _files.Count > 0;

    /// <summary>当前壁纸文件（尚未轮播时为 null）。</summary>
    public string? Current => _index >= 0 && _index < _files.Count ? _files[_index] : null;

    /// <summary>回到轮播起点（重新开始时用）。</summary>
    public void Reset() => _index = -1;

    /// <summary>推进到下一张并返回；没有素材时返回 null。</summary>
    public string? Advance()
    {
        if (_files.Count == 0)
        {
            return null;
        }

        if (_files.Count == 1)
        {
            _index = 0;
            return _files[0];
        }

        if (_order == WallpaperOrder.Random)
        {
            var next = _index;
            while (next == _index)
            {
                next = _random.Next(_files.Count);
            }

            _index = next;
        }
        else
        {
            _index = (_index + 1) % _files.Count;
        }

        return _files[_index];
    }

    private void Shuffle(List<string> files)
    {
        for (var i = files.Count - 1; i > 0; i--)
        {
            var j = _random.Next(i + 1);
            (files[i], files[j]) = (files[j], files[i]);
        }
    }
}
