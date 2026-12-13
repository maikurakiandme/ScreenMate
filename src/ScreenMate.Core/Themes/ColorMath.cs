namespace ScreenMate.Core.Themes;

/// <summary>
/// HSV ↔ RGB 换算（选色器用；纯函数，有单测）。
///
/// <para>约定：<paramref name="h" /> 用度（0 ≤ h &lt; 360），<c>s</c> / <c>v</c> 用 0..1。
/// 从 RGB 反推时 h 在 [0,360)；灰阶（s=0）时 h 约定为 0。</para>
/// </summary>
public static class ColorMath
{
    /// <summary>RGB → HSV。</summary>
    /// <param name="color">RGB 颜色（忽略 alpha）。</param>
    /// <returns>(h 度, s 0..1, v 0..1)。</returns>
    public static (double H, double S, double V) RgbToHsv(ThemeColor color)
    {
        var r = color.R / 255.0;
        var g = color.G / 255.0;
        var b = color.B / 255.0;

        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var delta = max - min;

        double h;
        if (delta <= 0)
        {
            h = 0;
        }
        else if (max == r)
        {
            h = 60 * (((g - b) / delta) % 6);
        }
        else if (max == g)
        {
            h = 60 * (((b - r) / delta) + 2);
        }
        else
        {
            h = 60 * (((r - g) / delta) + 4);
        }

        if (h < 0)
        {
            h += 360;
        }

        var s = max <= 0 ? 0 : delta / max;
        return (h, s, max);
    }

    /// <summary>HSV → RGB（不透明）。</summary>
    /// <param name="h">色相（度；会先对 360 取模）。</param>
    /// <param name="s">饱和度（0..1，越界会被夹）。</param>
    /// <param name="v">明度（0..1，越界会被夹）。</param>
    /// <returns>RGB 颜色。</returns>
    public static ThemeColor HsvToRgb(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);

        var c = v * s;
        var x = c * (1 - Math.Abs(((h / 60) % 2) - 1));
        var m = v - c;

        (double R, double G, double B) rgb = (h / 60) switch
        {
            < 1 => (c, x, 0),
            < 2 => (x, c, 0),
            < 3 => (0, c, x),
            < 4 => (0, x, c),
            < 5 => (x, 0, c),
            _ => (c, 0, x),
        };

        return new ThemeColor(
            (byte)Math.Round((rgb.R + m) * 255),
            (byte)Math.Round((rgb.G + m) * 255),
            (byte)Math.Round((rgb.B + m) * 255));
    }
}
