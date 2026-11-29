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

/// <summary>壁纸素材条目：一个文件 + 它的类型（图片 / 视频）。</summary>
public sealed record WallpaperItem(string Path, WallpaperKind Kind);

/// <summary>
/// 壁纸摘要（供设置页显示提示用）：纯派生自 <see cref="WallpaperCatalog.Items" />，可单测。
/// </summary>
/// <param name="Kind">整体类型。</param>
/// <param name="Total">素材总数（网页壁纸 = 地址数）。</param>
/// <param name="Images">图片数。</param>
/// <param name="Videos">视频数。</param>
/// <param name="Webs">网页数（远程地址或本地 html）。</param>
public sealed record WallpaperSummary(WallpaperKind Kind, int Total, int Images, int Videos, int Webs);

/// <summary>
/// 素材目录：把「单文件 / 文件夹 / 网页地址」统一成一份可轮播的列表。
/// 支持图片、视频（mp4 / webm / m4v，页内 &lt;video&gt; 系统硬解，见 docs/research/04-video-decode-pipeline.md）
/// 与网页（http(s):// 地址或本地 .html，页内 &lt;iframe&gt; 壁纸层，见 docs/design/06-web-wallpaper.md）。
/// 纯逻辑，不碰 UI 与 WebView2（便于单测）。
/// </summary>
public sealed class WallpaperCatalog
{
    private static readonly string[] ImageExtensions =
    {
        ".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp", ".tif", ".tiff",
    };

    private static readonly string[] VideoExtensions =
    {
        ".mp4", ".webm", ".m4v",
    };

    private static readonly string[] WebExtensions =
    {
        ".html", ".htm",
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

        // 网页壁纸：http(s):// 开头。多个地址用空白分隔，按轮播间隔切换（URL 里不会出现裸空格）。
        if (IsRemoteUrl(path))
        {
            Kind = WallpaperKind.Web;
            RootFolder = string.Empty;
            _items = path
                .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Where(IsRemoteUrl)
                .Select(u => new WallpaperItem(u, WallpaperKind.Web))
                .ToList();

            if (_order == WallpaperOrder.Random && _items.Count > 1)
            {
                Shuffle(_items);
            }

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

    /// <summary>按扩展名判断素材类型；不认识的一律忽略。</summary>
    private static WallpaperKind Classify(string file)
    {
        var extension = Path.GetExtension(file).ToLowerInvariant();
        if (VideoExtensions.Contains(extension))
        {
            return WallpaperKind.Video;
        }

        if (ImageExtensions.Contains(extension))
        {
            return WallpaperKind.Image;
        }

        if (WebExtensions.Contains(extension))
        {
            return WallpaperKind.Web;
        }

        return WallpaperKind.None;
    }

    /// <summary>是否远程网页地址（网页壁纸的 URL 语义）。</summary>
    public static bool IsRemoteUrl(string value)
        => value.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 摘要计数：设置页用它显示「几张图 / 几个视频 / 几个网页」。
    /// 放在这里而不是 UI 里，是为了避免**两份素材判定逻辑**（UI 自己枚举一遍扩展名，
    /// 久而久之与真实轮播内容不一致）。
    /// </summary>
    public WallpaperSummary Summary()
    {
        var images = _items.Count(i => i.Kind == WallpaperKind.Image);
        var videos = _items.Count(i => i.Kind == WallpaperKind.Video);
        var webs = _items.Count(i => i.Kind == WallpaperKind.Web);
        return new WallpaperSummary(Kind, _items.Count, images, videos, webs);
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
