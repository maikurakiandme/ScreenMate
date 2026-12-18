namespace ScreenMate.Content;

/// <summary>
/// 图片文件校验（纯逻辑）：按魔数 + 最小字节数 + 文件尾 / 声明长度判断「是不是一张完整可用的图片」。
///
/// <para>为什么要校验：网络壁纸以前只判 <c>bytes.Length &gt; 0</c>，
/// 代理 / 运营商返回的 200 HTML 错误页、半张图会被存成 .jpg 收下；
/// 下次启动幂等逻辑看到「文件存在且非空」又不再重下 → 壁纸永久黑屏（docs/design/44 §二）。</para>
/// </summary>
public static class ImageFileValidator
{
    /// <summary>最小可用图片大小（壁纸至少几十 KB；这里只挡 0 字节 / 几字节的假文件）。</summary>
    public const int MinBytes = 1024;

    private const int HeaderSize = 32;
    private const int TailSize = 64;

    /// <summary>按完整字节判断是不是一张完整图片（下载后校验用）。</summary>
    public static bool LooksLikeImage(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < MinBytes)
        {
            return false;
        }

        return IsValid(
            bytes[..Math.Min(HeaderSize, bytes.Length)],
            bytes[^Math.Min(TailSize, bytes.Length)..],
            bytes.Length);
    }

    /// <summary>磁盘上的文件是不是一张可用图片（只读头尾 + 长度，不整文件读入）。</summary>
    public static bool IsValidImageFile(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists || info.Length < MinBytes)
            {
                return false;
            }

            Span<byte> header = stackalloc byte[HeaderSize];
            Span<byte> tail = stackalloc byte[TailSize];
            using var stream = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var headerRead = stream.Read(header);
            var tailLength = (int)Math.Min(TailSize, stream.Length);
            stream.Seek(-tailLength, SeekOrigin.End);
            var tailRead = stream.Read(tail[..tailLength]);
            if (headerRead < 12 || tailRead < 2)
            {
                return false;
            }

            return IsValid(header[..headerRead], tail[..tailRead], info.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsValid(ReadOnlySpan<byte> header, ReadOnlySpan<byte> tail, long totalLength)
    {
        if (totalLength < MinBytes || header.Length < 12)
        {
            return false;
        }

        // JPEG：FF D8 FF 开头 + FF D9 结尾（尾段允许少量填充 / 尾部数据）。
        if (header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
        {
            for (var i = tail.Length - 2; i >= 0; i--)
            {
                if (tail[i] == 0xFF && tail[i + 1] == 0xD9)
                {
                    return true;
                }
            }

            return false;
        }

        // PNG：8 字节签名 + 末尾 IEND 块（49 45 4E 44 AE 42 60 82）+ IHDR 宽高合理。
        if (header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
            && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
        {
            if (tail.Length < 8)
            {
                return false;
            }

            var tailEnd = tail[^8..];
            if (tailEnd[0] != 0x49 || tailEnd[1] != 0x45 || tailEnd[2] != 0x4E || tailEnd[3] != 0x44
                || tailEnd[4] != 0xAE || tailEnd[5] != 0x42 || tailEnd[6] != 0x60 || tailEnd[7] != 0x82)
            {
                return false;
            }

            if (header.Length >= 24)
            {
                var width = ReadUInt32BigEndian(header[16..20]);
                var height = ReadUInt32BigEndian(header[20..24]);
                if (width == 0 || height == 0 || (ulong)width * height > 120_000_000UL)
                {
                    return false;
                }
            }

            return true;
        }

        // GIF：GIF87a / GIF89a + 结尾 3B。
        if (header[0] == (byte)'G' && header[1] == (byte)'I' && header[2] == (byte)'F'
            && header[3] == (byte)'8' && (header[4] == (byte)'7' || header[4] == (byte)'9')
            && header[5] == (byte)'a')
        {
            return tail.Length > 0 && tail[^1] == 0x3B;
        }

        // WebP：RIFF....WEBP + RIFF 声明长度与文件长度一致。
        if (header[0] == (byte)'R' && header[1] == (byte)'I' && header[2] == (byte)'F' && header[3] == (byte)'F'
            && header[8] == (byte)'W' && header[9] == (byte)'E' && header[10] == (byte)'B' && header[11] == (byte)'P')
        {
            var declared = ReadUInt32LittleEndian(header[4..8]) + 8L;
            return declared >= MinBytes && totalLength >= declared && totalLength <= declared + 32;
        }

        // BMP：BM + 头里声明的文件大小（不超出实际长度）。
        if (header[0] == (byte)'B' && header[1] == (byte)'M')
        {
            var declared = ReadUInt32LittleEndian(header[2..6]);
            return declared >= MinBytes && totalLength >= declared;
        }

        return false;
    }

    private static uint ReadUInt32BigEndian(ReadOnlySpan<byte> b)
        => ((uint)b[0] << 24) | ((uint)b[1] << 16) | ((uint)b[2] << 8) | b[3];

    private static uint ReadUInt32LittleEndian(ReadOnlySpan<byte> b)
        => b[0] | ((uint)b[1] << 8) | ((uint)b[2] << 16) | ((uint)b[3] << 24);
}
