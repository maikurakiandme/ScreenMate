namespace ScreenMate.Core.Themes;

/// <summary>
/// 系统强调色调色板的解析（纯逻辑，可单测）。
///
/// <para><b>数据来自哪</b>：注册表
/// <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\Accent\AccentPalette</c>
/// （REG_BINARY，8 个 DWORD = 32 字节）。</para>
///
/// <para><b>字节序是坑</b>：每个 DWORD 是 <c>0x00BBGGRR</c>（COLORREF 序，<b>低字节是红</b>），
/// 按 <c>#RRGGBB</c> 读会得到「红蓝互换」的颜色 —— 那种错肉眼看不出来，但用户一眼觉得「颜色怪」。</para>
///
/// <para><b>取第几项</b>：调色板依次是 [浅3, 浅2, 浅1, <b>强调色</b>, 深1, 深2, 深3, 强调色]，
/// 强调色在**第 4 项（索引 3）**。</para>
/// </summary>
public static class ThemeAccentPalette
{
    /// <summary>调色板长度（8 个 DWORD）。</summary>
    public const int PaletteBytes = 32;

    /// <summary>强调色在调色板里的索引（第 4 项）。</summary>
    public const int AccentIndex = 3;

    /// <summary>
    /// 从调色板字节里取强调色。
    /// </summary>
    /// <param name="data">调色板字节（REG_BINARY 的原始内容）。</param>
    /// <param name="accent">取到的强调色。</param>
    /// <returns>能否取到（数据长度不足 / 全零都算取不到）。</returns>
    public static bool TryReadAccent(ReadOnlySpan<byte> data, out ThemeColor accent)
    {
        accent = default;

        if (data.Length < PaletteBytes)
        {
            return false;
        }

        var offset = AccentIndex * 4;
        var value = (uint)(data[offset] | (data[offset + 1] << 8) | (data[offset + 2] << 16) | (data[offset + 3] << 24));

        // COLORREF 序：低字节 = 红
        var color = new ThemeColor((byte)(value & 0xFF), (byte)((value >> 8) & 0xFF), (byte)((value >> 16) & 0xFF));

        // 全零 = 没设置过强调色（用默认色）。
        if (color.R == 0 && color.G == 0 && color.B == 0)
        {
            return false;
        }

        accent = color;
        return true;
    }
}
