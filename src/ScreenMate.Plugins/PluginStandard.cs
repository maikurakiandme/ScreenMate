using System.Text.RegularExpressions;

namespace ScreenMate.Plugins;

/// <summary>
/// 插件规范（docs/design/42-plugin-standard.md）里**宿主强制**的常量与纯规则：
/// id 字符集、能力白名单、设置类型、分类、文件类型黑名单、URL / 路径校验。
///
/// <para>这里只放可单测的纯逻辑；解析与报错文案在 <see cref="PluginManifestParser"/>。
/// 仓库内的插件（内置 + 模板）由 <c>tools/check-plugins.py</c> 做同一套规则的静态门禁。</para>
/// </summary>
public static class PluginStandard
{
    /// <summary>当前插件 API 主版本（与 manifest 的 <c>apiVersion</c> 对应）。</summary>
    public const int SupportedApiVersion = 1;

    /// <summary>插件 id 最长长度（同时用于目录名与卸载路径校验）。</summary>
    public const int MaxIdLength = 64;

    public const int MaxNameLength = 48;

    public const int MaxDescriptionLength = 120;

    public const int MaxAuthorLength = 64;

    public const int MaxSettingKeyLength = 32;

    /// <summary>设置项说明（manifest settings[].description）最长长度。</summary>
    public const int MaxSettingDescriptionLength = 200;

    /// <summary>select 选项显示名（manifest settings[].optionLabels）最长长度。</summary>
    public const int MaxOptionLabelLength = 40;

    /// <summary>密钥说明（manifest secrets[].description）最长长度（docs/design/42 §2.3）。</summary>
    public const int MaxSecretDescriptionLength = 200;

    /// <summary>网格占用（<c>size.w/h</c>）的合法范围：1..4 格。</summary>
    public const int MaxGridSpan = 4;

    /// <summary>自由布局最小尺寸（CSS 像素）的上限。</summary>
    public const int MaxMinSize = 2000;

    public const int MaxTags = 8;

    public const int MaxTagLength = 24;

    /// <summary>能力白名单：manifest 的 <c>permissions</c> 只能从这里取。</summary>
    public static readonly IReadOnlyList<string> SupportedPermissions =
        new[] { "time", "system-stats", "net", "tray" };

    /// <summary>设置项支持的类型。</summary>
    public static readonly IReadOnlyList<string> SupportedSettingTypes =
        new[] { "boolean", "string", "number", "select", "places" };

    /// <summary>places 设置最多条目数（自动定位 + 地点合计）。</summary>
    public const int MaxPlaceItems = 8;

    /// <summary>places 条目名称最长长度。</summary>
    public const int MaxPlaceNameLength = 40;

    /// <summary>places 条目地区说明最长长度。</summary>
    public const int MaxPlaceRegionLength = 60;

    /// <summary>插件分类白名单（插件市场 / 列表分组用）。</summary>
    public static readonly IReadOnlyList<string> SupportedCategories =
        new[] { "time", "calendar", "productivity", "system", "weather", "finance", "media", "ambient", "other" };

    /// <summary>市场截图允许的扩展名（manifest 可选字段 <c>screenshot</c>，docs/design/42 §二）。</summary>
    public static readonly IReadOnlySet<string> ScreenshotExtensions = new HashSet<string>(
        new[] { ".png", ".jpg", ".jpeg", ".webp" },
        StringComparer.OrdinalIgnoreCase);

    /// <summary>市场截图体积上限（512KB）。</summary>
    public const long MaxScreenshotBytes = 512 * 1024;

    /// <summary>
    /// 插件包内**禁止**出现的可执行文件类型（安装/门禁都会检查）。
    /// 插件是 Web 模块，没有任何理由携带原生可执行文件。
    /// </summary>
    public static readonly IReadOnlySet<string> ForbiddenPackageExtensions = new HashSet<string>(
        new[]
        {
            ".exe", ".dll", ".com", ".scr", ".msi", ".sys", ".drv", ".cpl",
            ".bat", ".cmd", ".ps1", ".psm1", ".vbs", ".vbe", ".hta", ".lnk", ".reg",
        },
        StringComparer.OrdinalIgnoreCase);

    private static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9._-]{0,63}$", RegexOptions.Compiled);

    private static readonly Regex SettingKeyPattern =
        new("^[A-Za-z][A-Za-z0-9_-]{0,31}$", RegexOptions.Compiled);

    private static readonly Regex PathSegmentPattern = new("^[A-Za-z0-9._-]+$", RegexOptions.Compiled);

    private static readonly Regex HostPattern =
        new("^(?=.{1,253}$)[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?(\\.[A-Za-z0-9]([A-Za-z0-9-]{0,61}[A-Za-z0-9])?)*$",
            RegexOptions.Compiled);

    private static readonly Regex LicensePattern = new("^[A-Za-z0-9.+\\-]{1,32}$", RegexOptions.Compiled);

    private static readonly Regex SemVerPattern = new(
        "^\\d+\\.\\d+\\.\\d+(-[0-9A-Za-z.-]+)?(\\+[0-9A-Za-z.-]+)?$",
        RegexOptions.Compiled);

    public static bool IsValidId(string? id)
        => !string.IsNullOrEmpty(id) && IdPattern.IsMatch(id);

    public static bool IsSupportedPermission(string? permission)
        => permission is not null
            && SupportedPermissions.Contains(permission, StringComparer.OrdinalIgnoreCase);

    public static bool IsSupportedSettingType(string? type)
        => type is not null
            && SupportedSettingTypes.Contains(type, StringComparer.OrdinalIgnoreCase);

    public static bool IsSupportedCategory(string? category)
        => category is not null
            && SupportedCategories.Contains(category, StringComparer.OrdinalIgnoreCase);

    public static bool IsValidSettingKey(string? key)
        => !string.IsNullOrEmpty(key) && SettingKeyPattern.IsMatch(key);

    public static bool IsValidHost(string? host)
    {
        if (string.IsNullOrWhiteSpace(host) || host.Contains("..", StringComparison.Ordinal))
        {
            return false;
        }

        return HostPattern.IsMatch(host);
    }

    public static bool IsValidLicense(string? license)
        => !string.IsNullOrEmpty(license) && LicensePattern.IsMatch(license);

    /// <summary>规范版本号必须是三段式 semver（major.minor.patch[-pre][+build]，不带 v 前缀）。</summary>
    public static bool IsStrictSemVer(string? version)
        => !string.IsNullOrEmpty(version) && SemVerPattern.IsMatch(version);

    /// <summary>
    /// manifest 里的相对路径（entry / style）：只允许 <c>a/b.js</c> 这类相对路径，
    /// 禁止绝对路径、盘符、反斜杠、<c>..</c> 与 URL 协议（防止越出插件根目录与虚拟主机）。
    /// </summary>
    public static bool IsSafeRelativePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Length > 256)
        {
            return false;
        }

        if (path.StartsWith('/') || path.StartsWith('\\') || path.Contains('\\')
            || path.Contains(':') || path.Contains("//", StringComparison.Ordinal))
        {
            return false;
        }

        var segments = path.Split('/');
        foreach (var segment in segments)
        {
            if (segment is "." or ".." || !PathSegmentPattern.IsMatch(segment))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>校验 https（或 http+https）绝对地址；均不接受凭据与其它协议。</summary>
    public static bool IsValidHttpUrl(string? url, bool httpsOnly)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            return false;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return false;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo))
        {
            return false;
        }

        if (httpsOnly)
        {
            return uri.Scheme == Uri.UriSchemeHttps;
        }

        return uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp;
    }
}
