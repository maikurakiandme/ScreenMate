namespace ScreenMate.Core.Themes;

/// <summary>
/// 主题颜色（RGBA，字节序固定）。
///
/// <para><b>为什么自己定义而不是用字符串</b>：同一批颜色要落到三个地方——
/// CSS（<c>#RRGGBB</c> 或 <c>rgba()</c>）、WPF（<c>#AARRGGBB</c>，字节序与 CSS 相反）、
/// 以及对比度计算。<b>字节序写反是这类改造最隐蔽的 bug</b>（半透明层变成不透明、
/// 或者颜色变成另一种颜色），所以颜色在 Core 里只有一种表示，输出格式由转换函数决定。</para>
///
/// <para>纯值对象，无依赖，可单测（见 <c>ThemeColorTests</c>）。</para>
/// </summary>
/// <param name="R">红。</param>
/// <param name="G">绿。</param>
/// <param name="B">蓝。</param>
/// <param name="A">透明度（0=全透，255=全不透）。</param>
public readonly record struct ThemeColor(byte R, byte G, byte B, byte A = 255)
{
    /// <summary>不透明黑。</summary>
    public static readonly ThemeColor Black = new(0, 0, 0);

    /// <summary>不透明白。</summary>
    public static readonly ThemeColor White = new(255, 255, 255);

    /// <summary>
    /// 解析颜色文本。支持的格式：
    /// <list type="bullet">
    /// <item><c>#RGB</c> / <c>#RRGGBB</c> / <c>#AARRGGBB</c>（WPF 字节序）</item>
    /// <item><c>rgb(r, g, b)</c> / <c>rgba(r, g, b, a)</c>（a 为 0..1 或 0..255）</item>
    /// </list>
    /// </summary>
    /// <param name="text">颜色文本。</param>
    /// <param name="color">解析结果。</param>
    /// <returns>能否解析。</returns>
    public static bool TryParse(string? text, out ThemeColor color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var s = text.Trim();

        if (s.StartsWith('#'))
        {
            return TryParseHex(s, out color);
        }

        if (s.StartsWith("rgb", StringComparison.OrdinalIgnoreCase))
        {
            return TryParseRgbFunction(s, out color);
        }

        return false;
    }

    /// <summary>解析颜色文本，失败抛异常（用于「token 表里的字面量写错了」这种编程错误）。</summary>
    /// <param name="text">颜色文本。</param>
    /// <returns>颜色。</returns>
    public static ThemeColor Parse(string text)
        => TryParse(text, out var color) ? color : throw new FormatException($"无法解析的颜色：{text}");

    private static bool TryParseHex(string s, out ThemeColor color)
    {
        color = default;
        var hex = s[1..];

        // #AARRGGBB（WPF 字节序）
        if (hex.Length == 8 && TryHex(hex, out var argb))
        {
            color = new ThemeColor((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, (byte)(argb >> 24));
            return true;
        }

        // #RRGGBB
        if (hex.Length == 6 && TryHex(hex, out var rgb))
        {
            color = new ThemeColor((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            return true;
        }

        // #RGB
        if (hex.Length == 3 && TryHex(hex, out var short3))
        {
            var r = (short3 >> 8) & 0xF;
            var g = (short3 >> 4) & 0xF;
            var b = short3 & 0xF;
            color = new ThemeColor((byte)(r * 17), (byte)(g * 17), (byte)(b * 17));
            return true;
        }

        return false;
    }

    private static bool TryParseRgbFunction(string s, out ThemeColor color)
    {
        color = default;
        var open = s.IndexOf('(');
        var close = s.LastIndexOf(')');
        if (open < 0 || close <= open)
        {
            return false;
        }

        var parts = s[(open + 1)..close]
            .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (parts.Length < 3)
        {
            return false;
        }

        if (!TryByte(parts[0], out var r) || !TryByte(parts[1], out var g) || !TryByte(parts[2], out var b))
        {
            return false;
        }

        var a = (byte)255;
        if (parts.Length >= 4)
        {
            if (!double.TryParse(parts[3], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var alpha))
            {
                return false;
            }

            // 0..1 视为比例，>1 视为 0..255。
            a = alpha <= 1 ? (byte)Math.Round(alpha * 255) : (byte)Math.Clamp(alpha, 0, 255);
        }

        color = new ThemeColor(r, g, b, a);
        return true;
    }

    private static bool TryByte(string text, out byte value)
    {
        value = 0;
        if (!int.TryParse(text, out var parsed) || parsed < 0 || parsed > 255)
        {
            return false;
        }

        value = (byte)parsed;
        return true;
    }

    private static bool TryHex(string hex, out int value)
    {
        value = 0;
        foreach (var c in hex)
        {
            var digit = c switch
            {
                >= '0' and <= '9' => c - '0',
                >= 'a' and <= 'f' => c - 'a' + 10,
                >= 'A' and <= 'F' => c - 'A' + 10,
                _ => -1,
            };

            if (digit < 0)
            {
                value = 0;
                return false;
            }

            value = (value << 4) | digit;
        }

        return true;
    }

    /// <summary>CSS 十六进制（<c>#RRGGBB</c>；不透明色用它，带 alpha 的另用 <see cref="ToCssRgba" />）。</summary>
    /// <returns>字符串。</returns>
    public string ToHexRgb() => $"#{R:X2}{G:X2}{B:X2}";

    /// <summary>WPF 十六进制（<c>#AARRGGBB</c>，**字节序与 CSS 相反**）。</summary>
    /// <returns>字符串。</returns>
    public string ToHexArgb() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    /// <summary>CSS <c>rgba(r, g, b, a)</c>（a 为 0..1，最多两位小数）。</summary>
    /// <returns>字符串。</returns>
    public string ToCssRgba() => $"rgba({R}, {G}, {B}, {Math.Round(A / 255d, 3).ToString(System.Globalization.CultureInfo.InvariantCulture)})";

    /// <summary>相对亮度（WCAG 2.x 定义）。</summary>
    /// <returns>0..1 之间的亮度。</returns>
    public double RelativeLuminance()
    {
        static double Channel(byte value)
        {
            var c = value / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(R) + 0.7152 * Channel(G) + 0.0722 * Channel(B);
    }

    /// <summary>
    /// 把半透明前景合成到不透明背景上（模拟「玻璃层压在壁纸上」的实际观感）。
    /// </summary>
    /// <param name="foreground">前景（可带 alpha）。</param>
    /// <param name="background">背景（不透明）。</param>
    /// <returns>合成后的不透明颜色。</returns>
    public static ThemeColor CompositeOver(ThemeColor foreground, ThemeColor background)
    {
        var alpha = foreground.A / 255d;
        static byte Mix(byte f, byte b, double a) => (byte)Math.Round(f * a + b * (1 - a));
        return new ThemeColor(
            Mix(foreground.R, background.R, alpha),
            Mix(foreground.G, background.G, alpha),
            Mix(foreground.B, background.B, alpha),
            255);
    }

    /// <summary>两色对比度（WCAG 2.x：1..21）。</summary>
    /// <param name="a">颜色一。</param>
    /// <param name="b">颜色二。</param>
    /// <returns>对比度。</returns>
    public static double ContrastRatio(ThemeColor a, ThemeColor b)
    {
        var la = a.RelativeLuminance();
        var lb = b.RelativeLuminance();
        var lighter = Math.Max(la, lb);
        var darker = Math.Min(la, lb);
        return (lighter + 0.05) / (darker + 0.05);
    }
}
