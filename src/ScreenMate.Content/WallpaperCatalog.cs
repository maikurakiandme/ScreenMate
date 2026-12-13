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

    /// <summary>从生效设置映射出壁纸配置（纯映射；组合根只调这一个入口，不自己拼字段）。</summary>
    public static WallpaperOptions FromSettings(AppSettings settings)
        => new(
            settings.WallpaperPath,
            settings.WallpaperIntervalSeconds,
            settings.WallpaperOrder,
            settings.WallpaperFit);
}

/// <summary>壁纸素材条目：一个图片文件。</summary>
public sealed record WallpaperItem(string Path, WallpaperKind Kind);

/// <summary>
/// 壁纸摘要（供设置页显示提示用）：纯派生自 <see cref="WallpaperCatalog.Items" />，可单测。
/// </summary>
/// <param name="Kind">整体类型。</param>
/// <param name="Total">素材总数。</param>
/// <param name="Images">图片数。</param>
public sealed record WallpaperSummary(WallpaperKind Kind, int Total, int Images);

/// <summary>
/// 素材目录：把「单图片文件 / 图片文件夹」统一成一份可轮播的列表。
/// 纯逻辑，不碰 UI 与 WebView2（便于单测）。
///
/// <para><b>只有图片</b>（2026-12-12 按用户要求删除视频与网页壁纸）：
/// 视频 / 网页 / 其它文件一律忽略，不算素材。</para>
/// </summary>
public sealed class WallpaperCatalog
{
    private static readonly string[] ImageExtensions =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff",
    };

    private readonly List<WallpaperItem> _items;
    private readonly WallpaperOrder _order;
    private readonly Random _random = new();
    private int _index = -1;

    public WallpaperCatalog(WallpaperOptions options)
    {
        _order = options.Order;

        var path = options.Path?.Trim() ?? string.Empty;
        if (path.Length == 0)
        {
            Kind = WallpaperKind.None;
            RootFolder = string.Empty;
            _items = new List<WallpaperItem>();
            return;
        }

        if (File.Exists(path))
        {
            var kind = Classify(path);
            Kind = kind;
            RootFolder = Path.GetDirectoryName(path) ?? string.Empty;
            _items = kind == WallpaperKind.None
                ? new List<WallpaperItem>()
                : new List<WallpaperItem> { new(path, kind) };
            return;
        }

        if (Directory.Exists(path))
        {
            Kind = WallpaperKind.Folder;
            RootFolder = path;
            _items = Directory
                .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .Select(f => new WallpaperItem(f, Classify(f)))
                .Where(i => i.Kind != WallpaperKind.None)
                .OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (_order == WallpaperOrder.Random)
            {
                Shuffle(_items);
            }

            return;
        }

        Kind = WallpaperKind.None;
        RootFolder = string.Empty;
        _items = new List<WallpaperItem>();
    }

    /// <summary>整体类型：单文件时是文件自身的类型，文件夹时是 <see cref="WallpaperKind.Folder" />。</summary>
    public WallpaperKind Kind { get; }

    /// <summary>素材根目录（虚拟主机映射到它，页面按文件名取素材）。</summary>
    public string RootFolder { get; }

    public IReadOnlyList<WallpaperItem> Items => _items;

    public bool HasItems => _items.Count > 0;

    /// <summary>当前壁纸条目（尚未轮播时为 null）。</summary>
    public WallpaperItem? Current => _index >= 0 && _index < _items.Count ? _items[_index] : null;

    /// <summary>回到轮播起点（重新开始时用）。</summary>
    public void Reset() => _index = -1;

    /// <summary>推进到下一个并返回；没有素材时返回 null。</summary>
    public WallpaperItem? Advance()
    {
        if (_items.Count == 0)
        {
            return null;
        }

        if (_items.Count == 1)
        {
            _index = 0;
            return _items[0];
        }

        if (_order == WallpaperOrder.Random)
        {
            var next = _index;
            while (next == _index)
            {
                next = _random.Next(_items.Count);
            }

            _index = next;
        }
        else
        {
            _index = (_index + 1) % _items.Count;
        }

        return _items[_index];
    }

    /// <summary>按扩展名判断素材类型；只有图片算壁纸，别的（含视频 / 网页）一律忽略。</summary>
    private static WallpaperKind Classify(string file)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();
        return ImageExtensions.Contains(extension) ? WallpaperKind.Image : WallpaperKind.None;
    }

    /// <summary>
    /// 摘要计数：设置页用它显示「几张图」。
    /// 放在这里而不是 UI 里，是为了避免**两份素材判定逻辑**（UI 自己枚举一遍扩展名，
    /// 久而久之与真实轮播内容不一致）。
    /// </summary>
    public WallpaperSummary Summary()
    {
        var images = _items.Count(i => i.Kind == WallpaperKind.Image);
        return new WallpaperSummary(Kind, _items.Count, images);
    }

    private static void Shuffle(List<WallpaperItem> items)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = Random.Shared.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }
}
