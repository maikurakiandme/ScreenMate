using System.Globalization;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 品牌色 / 渐变主题（来源：插件 manifest 的 <c>theme.providers</c>）。
///
/// <para><b>为什么颜色要进 manifest</b>：v1.7.1 的托盘色是手写的第二份定义，
/// 和副屏卡片对不上（副屏 MiMo 是纯色，托盘却成了渐变，见 docs/archive/25 根因①）。
/// 颜色只有一份来源，副屏 JS 与宿主 C# 都读它，才不会再次漂移。</para>
/// </summary>
/// <param name="Name">来源显示名（"MiniMax" / "MiMo"）。</param>
/// <param name="Accent">主色 #RRGGBB（圆点、进度条起点）。</param>
/// <param name="AccentTo">渐变终点 #RRGGBB（null = 纯色）。</param>
public sealed record TrayProviderTheme(string Name, string Accent, string? AccentTo = null)
{
    /// <summary>是否是渐变（品牌色本身是渐变时才用）。</summary>
    public bool IsGradient => !string.IsNullOrWhiteSpace(AccentTo);

    /// <summary>颜色格式是否合法（#RRGGBB）。</summary>
    public static bool IsValidHex(string? hex) => TryParseHex(hex, out _, out _, out _);

    /// <summary>
    /// 解析 #RRGGBB（忽略大小写，允许省略 #）。
    /// 解析不出来返回 false（调用方应当回落到默认色，而不是画一个错的颜色）。
    /// </summary>
    public static bool TryParseHex(string? hex, out byte r, out byte g, out byte b)
    {
        r = g = b = 0;

        if (string.IsNullOrWhiteSpace(hex))
        {
            return false;
        }

        var text = hex.Trim().TrimStart('#');
        if (text.Length != 6
            || !uint.TryParse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        r = (byte)((value >> 16) & 0xFF);
        g = (byte)((value >> 8) & 0xFF);
        b = (byte)(value & 0xFF);
        return true;
    }
}
