using System.Text;

namespace ScreenMate.Core.Themes;

/// <summary>
/// token 名 → 各处资源名的映射（CSS 变量名 / XAML 资源键）。
///
/// <para><b>为什么要集中映射</b>：token 名只有一份（<see cref="ThemeTokens" />），
/// 但要落到 CSS 变量（<c>--surface-base</c>）与 XAML 资源键（<c>SurfaceBaseBrush</c>）两套命名。
/// 映射写死在两边 → 改名时必然漏一处 → 样式「看着没生效」。</para>
/// </summary>
public static class ThemeNaming
{
    /// <summary>token 名 → CSS 变量名（含 <c>--</c>）。例：<c>SurfaceBase</c> → <c>--surface-base</c>。</summary>
    /// <param name="tokenName">token 名（PascalCase）。</param>
    /// <returns>CSS 变量名。</returns>
    public static string ToCssVariable(string tokenName)
    {
        if (string.IsNullOrWhiteSpace(tokenName))
        {
            throw new ArgumentException("token 名为空", nameof(tokenName));
        }

        var sb = new StringBuilder("--");
        for (var i = 0; i < tokenName.Length; i++)
        {
            var c = tokenName[i];

            if (char.IsUpper(c))
            {
                if (i > 0)
                {
                    sb.Append('-');
                }

                sb.Append(char.ToLowerInvariant(c));
                continue;
            }

            // 数字跟在字母后面时另起一段：Body1 → body-1、Space4 → space-4。
            if (char.IsDigit(c) && i > 0 && char.IsLetter(tokenName[i - 1]))
            {
                sb.Append('-');
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    /// <summary>颜色 token → XAML 画刷资源键。例：<c>SurfaceBase</c> → <c>SurfaceBaseBrush</c>。</summary>
    /// <param name="tokenName">token 名。</param>
    /// <returns>资源键。</returns>
    public static string ToBrushKey(string tokenName) => tokenName + "Brush";

    /// <summary>数值 token → XAML 数值资源键。例：<c>RadiusMd</c> → <c>RadiusMdValue</c>。</summary>
    /// <param name="tokenName">token 名。</param>
    /// <returns>资源键。</returns>
    public static string ToNumberKey(string tokenName) => tokenName + "Value";
}
