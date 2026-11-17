namespace ScreenMate.Core.Takeover;

/// <summary>
/// 快捷键组合的解析结果（修饰键 + 主键）。
/// 修饰键位与 Win32 一致：ALT=1 / CTRL=2 / SHIFT=4 / WIN=8。
/// </summary>
public sealed record HotkeyGesture(uint Modifiers, uint VirtualKey)
{
    public const uint ModAlt = 0x0001;
    public const uint ModControl = 0x0002;
    public const uint ModShift = 0x0004;
    public const uint ModWin = 0x0008;

    /// <summary>按住时不重复触发（Windows 7+）。</summary>
    public const uint ModNoRepeat = 0x4000;

    /// <summary>解析 "Ctrl+Alt+M" 这类写法；无法识别时返回 null。</summary>
    public static HotkeyGesture? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return null;
        }

        uint modifiers = 0;
        uint key = 0;

        foreach (var part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    modifiers |= ModControl;
                    break;
                case "alt" or "menu":
                    modifiers |= ModAlt;
                    break;
                case "shift":
                    modifiers |= ModShift;
                    break;
                case "win" or "windows":
                    modifiers |= ModWin;
                    break;
                default:
                    if (part.Length == 1 && char.IsLetterOrDigit(part[0]))
                    {
                        key = char.ToUpperInvariant(part[0]);
                    }
                    else if (part.Length > 1
                        && part[0] is 'F' or 'f'
                        && int.TryParse(part[1..], out var f)
                        && f is >= 1 and <= 24)
                    {
                        key = 0x70 + (uint)(f - 1);
                    }
                    else
                    {
                        return null;
                    }

                    break;
            }
        }

        return key == 0 ? null : new HotkeyGesture(modifiers, key);
    }
}
