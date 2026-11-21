using System.Globalization;

namespace ScreenMate.Core.Update;

/// <summary>
/// 语义化版本（semver2 子集）：<c>major.minor.patch[-预发布][+构建]</c>。
/// </summary>
/// <remarks>
/// 更新框架（Velopack）的包版本必须是这个形态，且不支持四段版本号（1.0.0.0），
/// 所以这里自己解析一份：既用于「关于」页展示当前版本，也用于纯逻辑比较（可单测）。
/// 解析刻意宽松：允许 1~3 段数字、允许带 v 前缀、允许缺省预发布/构建段。
/// </remarks>
public sealed record SemanticVersion
{
    public SemanticVersion(int major, int minor, int patch, string? prerelease = null, string? build = null)
    {
        if (major < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(major));
        }

        if (minor < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(minor));
        }

        if (patch < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(patch));
        }

        Major = major;
        Minor = minor;
        Patch = patch;
        Prerelease = string.IsNullOrWhiteSpace(prerelease) ? null : prerelease;
        Build = string.IsNullOrWhiteSpace(build) ? null : build;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    /// <summary>预发布标识（如 <c>beta.1</c>）；没有则为 null。</summary>
    public string? Prerelease { get; }

    /// <summary>构建元数据（如 <c>20261118</c>）；不参与比较。</summary>
    public string? Build { get; }

    public bool IsPrerelease => Prerelease is not null;

    /// <summary>解析版本字符串；失败返回 false。</summary>
    public static bool TryParse(string? text, out SemanticVersion version)
    {
        version = null!;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var text2 = text.Trim();
        if (text2.StartsWith('v') || text2.StartsWith('V'))
        {
            text2 = text2[1..];
        }

        // 构建元数据（+ 之后）不参与比较，单独摘出来。
        string? build = null;
        var plus = text2.IndexOf('+');
        if (plus >= 0)
        {
            build = text2[(plus + 1)..];
            text2 = text2[..plus];
        }

        // 预发布（第一个 - 之后）。
        string? prerelease = null;
        var dash = text2.IndexOf('-');
        if (dash >= 0)
        {
            prerelease = text2[(dash + 1)..];
            text2 = text2[..dash];
        }

        var parts = text2.Split('.', StringSplitOptions.None);
        if (parts.Length is 0 or > 3)
        {
            return false;
        }

        var numbers = new int[3];
        for (var i = 0; i < parts.Length; i++)
        {
            if (!int.TryParse(parts[i], NumberStyles.None, CultureInfo.InvariantCulture, out var value))
            {
                return false;
            }

            numbers[i] = value;
        }

        if (prerelease is not null && prerelease.Length == 0)
        {
            return false;
        }

        if (build is not null && build.Length == 0)
        {
            return false;
        }

        version = new SemanticVersion(numbers[0], numbers[1], numbers[2], prerelease, build);
        return true;
    }

    /// <summary>解析版本字符串；失败抛 <see cref="FormatException"/>。</summary>
    public static SemanticVersion Parse(string text)
        => TryParse(text, out var version) ? version : throw new FormatException($"不是合法的版本号：{text}");

    /// <summary>按 semver 规则比较：主版本 → 次版本 → 修订号 → 预发布标识。</summary>
    public int CompareTo(SemanticVersion? other)
    {
        if (other is null)
        {
            return 1;
        }

        var result = Major.CompareTo(other.Major);
        if (result != 0)
        {
            return result;
        }

        result = Minor.CompareTo(other.Minor);
        if (result != 0)
        {
            return result;
        }

        result = Patch.CompareTo(other.Patch);
        if (result != 0)
        {
            return result;
        }

        return ComparePrerelease(Prerelease, other.Prerelease);
    }

    /// <summary>比较两个预发布标识：null（正式版）大于任何预发布版；逐段按 semver 规则比。</summary>
    private static int ComparePrerelease(string? left, string? right)
    {
        if (left is null && right is null)
        {
            return 0;
        }

        if (left is null)
        {
            return 1;
        }

        if (right is null)
        {
            return -1;
        }

        var leftParts = left.Split('.', StringSplitOptions.None);
        var rightParts = right.Split('.', StringSplitOptions.None);
        var count = Math.Max(leftParts.Length, rightParts.Length);

        for (var i = 0; i < count; i++)
        {
            if (i >= leftParts.Length)
            {
                return -1;
            }

            if (i >= rightParts.Length)
            {
                return 1;
            }

            var l = leftParts[i];
            var r = rightParts[i];

            var lNumeric = int.TryParse(l, NumberStyles.None, CultureInfo.InvariantCulture, out var ln);
            var rNumeric = int.TryParse(r, NumberStyles.None, CultureInfo.InvariantCulture, out var rn);

            if (lNumeric && rNumeric)
            {
                var cmp = ln.CompareTo(rn);
                if (cmp != 0)
                {
                    return cmp;
                }

                continue;
            }

            // 数字段小于字母段（semver：纯数字标识优先级更低）。
            if (lNumeric != rNumeric)
            {
                return lNumeric ? -1 : 1;
            }

            var strCmp = string.CompareOrdinal(l, r);
            if (strCmp != 0)
            {
                return strCmp < 0 ? -1 : 1;
            }
        }

        return 0;
    }

    public static bool operator >(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) > 0;

    public static bool operator <(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) < 0;

    public static bool operator >=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) >= 0;

    public static bool operator <=(SemanticVersion left, SemanticVersion right) => left.CompareTo(right) <= 0;

    /// <summary>
    /// 相等性按 semver 优先级判定：忽略构建元数据（1.0.0+a 与 1.0.0+b 视为同一版本）。
    /// </summary>
    public bool Equals(SemanticVersion? other)
        => other is not null
            && Major == other.Major
            && Minor == other.Minor
            && Patch == other.Patch
            && string.Equals(Prerelease, other.Prerelease, StringComparison.Ordinal);

    public override int GetHashCode()
        => HashCode.Combine(Major, Minor, Patch, Prerelease);

    /// <summary>规范化显示：<c>major.minor.patch[-预发布][+构建]</c>（省略缺省段）。</summary>
    public override string ToString()
    {
        var text = $"{Major}.{Minor}.{Patch}";
        if (Prerelease is not null)
        {
            text += $"-{Prerelease}";
        }

        if (Build is not null)
        {
            text += $"+{Build}";
        }

        return text;
    }
}
