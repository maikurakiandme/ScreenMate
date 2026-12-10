using System.Globalization;

namespace ScreenMate.Core.Themes;

/// <summary>
/// 三次贝塞尔缓动曲线（<c>cubic-bezier(x1, y1, x2, y2)</c>）—— 与 CSS / Fluent 2 的写法一致。
/// </summary>
/// <param name="X1">第一个控制点的 x（必须在 0..1）。</param>
/// <param name="Y1">第一个控制点的 y。</param>
/// <param name="X2">第二个控制点的 x（必须在 0..1）。</param>
/// <param name="Y2">第二个控制点的 y。</param>
public readonly record struct CubicBezier(double X1, double Y1, double X2, double Y2)
{
    /// <summary>两个控制点的 x 是否都在 0..1（WPF 的 <c>KeySpline</c> 要求如此）。</summary>
    public bool IsValidForKeySpline => X1 is >= 0 and <= 1 && X2 is >= 0 and <= 1;
}

/// <summary>
/// 缓动 token 的解析（纯逻辑，可单测）。
///
/// <para><b>为什么单独一个类</b>：官方曲线在 token 表里是 CSS 写法
/// （<c>cubic-bezier(0.33, 0, 0.67, 1)</c>），WPF 侧要的是 <c>KeySpline</c> 的四个数。
/// 解析放在 Core 是为了有回归网 —— App 层没有自动化测试，解析写错只会表现为
/// 「动画曲线不对」，肉眼几乎看不出来（docs/design/40 §八）。</para>
/// </summary>
public static class ThemeEasing
{
    /// <summary>解析 <c>cubic-bezier(x1, y1, x2, y2)</c>。</summary>
    /// <param name="value">token 值。</param>
    /// <param name="curve">解析结果。</param>
    /// <returns>能否解析。</returns>
    public static bool TryParseCubicBezier(string? value, out CubicBezier curve)
    {
        curve = default;

        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var text = value.Trim();
        const string prefix = "cubic-bezier(";

        if (!text.StartsWith(prefix, StringComparison.Ordinal) || !text.EndsWith(')'))
        {
            return false;
        }

        var parts = text[prefix.Length..^1].Split(',');
        if (parts.Length != 4)
        {
            return false;
        }

        var numbers = new double[4];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!double.TryParse(parts[i].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out numbers[i]))
            {
                return false;
            }
        }

        curve = new CubicBezier(numbers[0], numbers[1], numbers[2], numbers[3]);
        return true;
    }

    /// <summary>解析并要求可用于 WPF 的 <c>KeySpline</c>（控制点 x 必须在 0..1）。</summary>
    /// <param name="value">token 值。</param>
    /// <param name="curve">解析结果。</param>
    /// <returns>能否解析且合法。</returns>
    public static bool TryParseKeySpline(string? value, out CubicBezier curve)
        => TryParseCubicBezier(value, out curve) && curve.IsValidForKeySpline;
}
