namespace ScreenMate.Content;

/// <summary>
/// 壁纸虚拟主机（<c>https://screenmate.wall.local/文件名</c>）的路径解析纯逻辑：
/// 只允许当前素材根目录下的<strong>顶层文件</strong>（与 <see cref="WallpaperCatalog" /> 只枚举顶层一致），
/// 拒绝 <c>..</c>、编码后的斜杠 / 反斜杠、子目录与越界路径。
/// </summary>
public static class WallpaperPathResolver
{
    /// <summary>按 URL 路径解析出素材根目录下的文件全路径与 MIME（文件不存在返回 false）。</summary>
    public static bool TryResolve(string? rootFolder, string? urlPath, out string fullPath, out string mime)
    {
        fullPath = string.Empty;
        mime = "application/octet-stream";

        if (string.IsNullOrWhiteSpace(rootFolder) || string.IsNullOrWhiteSpace(urlPath))
        {
            return false;
        }

        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(urlPath);
        }
        catch (UriFormatException)
        {
            return false;
        }

        decoded = decoded.TrimStart('/');
        if (decoded.Length == 0
            || decoded.Contains('/')
            || decoded.Contains('\\')
            || decoded.Contains("..", StringComparison.Ordinal)
            || decoded.Contains(':'))
        {
            return false;
        }

        var rootFull = Path.GetFullPath(rootFolder);
        var candidate = Path.GetFullPath(Path.Combine(rootFull, decoded));
        var rootWithSeparator = rootFull.EndsWith(Path.DirectorySeparatorChar)
            ? rootFull
            : rootFull + Path.DirectorySeparatorChar;

        // 必须正好落在根目录下（顶层文件），防目录穿越。
        if (!candidate.StartsWith(rootWithSeparator, StringComparison.OrdinalIgnoreCase)
            || !File.Exists(candidate))
        {
            return false;
        }

        fullPath = candidate;
        mime = MimeFor(decoded);
        return true;
    }

    /// <summary>按扩展名给 MIME。</summary>
    public static string MimeFor(string fileName) => Path.GetExtension(fileName).ToLowerInvariant() switch
    {
        ".jpg" or ".jpeg" => "image/jpeg",
        ".png" => "image/png",
        ".gif" => "image/gif",
        ".webp" => "image/webp",
        ".bmp" => "image/bmp",
        ".tif" or ".tiff" => "image/tiff",
        ".svg" => "image/svg+xml",
        _ => "application/octet-stream",
    };
}
