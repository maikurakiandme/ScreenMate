using System.Text.Json;

using ScreenMate.Core.Tray;

namespace ScreenMate.Plugins;

/// <summary>manifest 里声明的一个控制台入口（设置窗口的「打开控制台」按钮）。</summary>
public sealed record PluginConsoleLink(string Label, string Url);

/// <summary>manifest 里声明的一个密钥项（值由宿主代持，插件永远拿不到明文）。</summary>
/// <param name="Key">密钥名（插件用它向宿主请求「带密钥的请求」）。</param>
/// <param name="Label">设置窗口里显示的名字。</param>
/// <param name="ConsoleLinks">去哪里拿这个密钥（国内/国际账号的页面不同，可给多个入口）。</param>
/// <param name="ProbeUrl">「测试连接」用的探测地址（可空）。</param>
/// <param name="Hosts">允许带这个密钥请求的域名白名单（精确匹配，忽略大小写）。</param>
/// <param name="UrlPrefixes">
/// 允许带这个密钥请求的 **URL 前缀**白名单（可选，docs/design/15）。
/// 声明后宿主强制要求请求 URL 命中前缀——只给域名白名单的话，
/// 插件（或冒用插件身份的人）能用这个 Key 请求该域名下的任意路径。
/// 未声明时回退到 <paramref name="Hosts"/> 的域名级判定（兼容旧插件）。
/// </param>
public sealed record PluginSecret(
    string Key,
    string Label,
    IReadOnlyList<PluginConsoleLink> ConsoleLinks,
    string? ProbeUrl,
    IReadOnlyList<string> Hosts,
    IReadOnlyList<string>? UrlPrefixes = null)
{
    /// <summary>实际生效的 URL 前缀白名单（没声明就是空 → 走域名级判定）。</summary>
    public IReadOnlyList<string> EffectiveUrlPrefixes => UrlPrefixes ?? Array.Empty<string>();
}

/// <summary>manifest 中声明的单个设置项。</summary>
public sealed record PluginSetting(
    string Key,
    string Type,
    string Label,
    JsonElement Default,
    IReadOnlyList<string> Options)
{
    public bool IsBoolean => string.Equals(Type, "boolean", StringComparison.OrdinalIgnoreCase);

    public bool IsNumber => string.Equals(Type, "number", StringComparison.OrdinalIgnoreCase);

    public bool IsSelect => string.Equals(Type, "select", StringComparison.OrdinalIgnoreCase);
}

/// <summary>插件 manifest.json 的强类型视图（契约见 docs/design/02-plugin-api-v1.md）。</summary>
/// <param name="Theme">
/// 品牌主题（provider id → 主题）。<b>颜色只有这一份来源</b>：副屏 JS 与宿主托盘都读它，
/// 避免两边各写一份常量又对不上（docs/archive/25 根因①）。老 manifest 没有这个字段照常加载。
/// </param>
public sealed record PluginManifest(
    string Id,
    string Name,
    string Version,
    int ApiVersion,
    string Entry,
    string? Style,
    int Width,
    int Height,
    IReadOnlyList<string> Permissions,
    IReadOnlyList<PluginSetting> Settings,
    IReadOnlyList<PluginSecret> Secrets,
    string? Description = null,
    string? Icon = null,
    IReadOnlyDictionary<string, TrayProviderTheme>? Theme = null,
    string? IconGlyph = null,
    int MinWidth = 0,
    int MinHeight = 0);
public sealed class PluginManifestException(string message) : Exception(message);

public static class PluginManifestParser
{
    public const int SupportedApiVersion = 1;

    public static PluginManifest Parse(string json)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;

        var id = RequiredString(root, "id");
        var name = RequiredString(root, "name");
        var version = RequiredString(root, "version");
        var entry = RequiredString(root, "entry");

        if (!root.TryGetProperty("apiVersion", out var av) || av.ValueKind != JsonValueKind.Number)
        {
            throw new PluginManifestException($"插件 {id} 的 manifest 缺少 apiVersion，已拒载。");
        }

        var apiVersion = av.GetInt32();
        if (apiVersion != SupportedApiVersion)
        {
            throw new PluginManifestException($"插件 {id} 的 apiVersion={apiVersion}，宿主支持 {SupportedApiVersion}，已拒载。");
        }

        var width = 1;
        var height = 1;
        if (root.TryGetProperty("size", out var size) && size.ValueKind == JsonValueKind.Object)
        {
            if (size.TryGetProperty("w", out var w) && w.ValueKind == JsonValueKind.Number)
            {
                width = w.GetInt32();
            }

            if (size.TryGetProperty("h", out var h) && h.ValueKind == JsonValueKind.Number)
            {
                height = h.GetInt32();
            }
        }

        // 可选：最小尺寸（CSS 像素，自由布局缩放时不得小于它；0 = 不声明）。
        var minWidth = 0;
        var minHeight = 0;
        if (root.TryGetProperty("minSize", out var minSize) && minSize.ValueKind == JsonValueKind.Object)
        {
            if (minSize.TryGetProperty("w", out var mw) && mw.ValueKind == JsonValueKind.Number)
            {
                minWidth = Math.Clamp(mw.GetInt32(), 0, 2000);
            }

            if (minSize.TryGetProperty("h", out var mh) && mh.ValueKind == JsonValueKind.Number)
            {
                minHeight = Math.Clamp(mh.GetInt32(), 0, 2000);
            }
        }

        var permissions = new List<string>();
        if (root.TryGetProperty("permissions", out var perms) && perms.ValueKind == JsonValueKind.Array)
        {
            permissions.AddRange(perms.EnumerateArray().Select(p => p.GetString() ?? string.Empty));
        }

        var settings = new List<PluginSetting>();
        if (root.TryGetProperty("settings", out var settingsEl) && settingsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in settingsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var key = item.TryGetProperty("key", out var k) && k.ValueKind == JsonValueKind.String
                    ? k.GetString()!
                    : null;
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                var type = item.TryGetProperty("type", out var t) && t.ValueKind == JsonValueKind.String
                    ? t.GetString()!
                    : "string";
                var label = item.TryGetProperty("label", out var l) && l.ValueKind == JsonValueKind.String
                    ? l.GetString()!
                    : key;
                var def = item.TryGetProperty("default", out var d) ? d.Clone() : default;

                var options = new List<string>();
                if (item.TryGetProperty("options", out var opts) && opts.ValueKind == JsonValueKind.Array)
                {
                    options.AddRange(opts.EnumerateArray().Select(o => o.GetString() ?? string.Empty));
                }

                settings.Add(new PluginSetting(key, type, label, def, options));
            }
        }

        var secrets = new List<PluginSecret>();
        if (root.TryGetProperty("secrets", out var secretsEl) && secretsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in secretsEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var key = item.TryGetProperty("key", out var sk) && sk.ValueKind == JsonValueKind.String
                    ? sk.GetString()
                    : null;
                if (string.IsNullOrEmpty(key))
                {
                    continue;
                }

                var label = item.TryGetProperty("label", out var sl) && sl.ValueKind == JsonValueKind.String
                    ? sl.GetString()!
                    : key;
                var consoleLinks = new List<PluginConsoleLink>();
                if (item.TryGetProperty("consoleUrl", out var cu) && cu.ValueKind == JsonValueKind.String)
                {
                    var url = cu.GetString();
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        consoleLinks.Add(new PluginConsoleLink("打开控制台", url));
                    }
                }

                if (item.TryGetProperty("consoleUrls", out var cul) && cul.ValueKind == JsonValueKind.Array)
                {
                    foreach (var link in cul.EnumerateArray())
                    {
                        if (link.ValueKind != JsonValueKind.Object)
                        {
                            continue;
                        }

                        var url = link.TryGetProperty("url", out var lu) && lu.ValueKind == JsonValueKind.String
                            ? lu.GetString()
                            : null;
                        if (string.IsNullOrWhiteSpace(url))
                        {
                            continue;
                        }

                        var linkLabel = link.TryGetProperty("label", out var ll) && ll.ValueKind == JsonValueKind.String
                            ? ll.GetString()!
                            : "打开控制台";
                        consoleLinks.Add(new PluginConsoleLink(linkLabel, url));
                    }
                }

                var probeUrl = item.TryGetProperty("probeUrl", out var pu) && pu.ValueKind == JsonValueKind.String
                    ? pu.GetString()
                    : null;

                var hosts = new List<string>();
                if (item.TryGetProperty("hosts", out var hostsEl) && hostsEl.ValueKind == JsonValueKind.Array)
                {
                    hosts.AddRange(hostsEl.EnumerateArray()
                        .Select(h => h.GetString() ?? string.Empty)
                        .Where(h => !string.IsNullOrWhiteSpace(h)));
                }

                var urlPrefixes = new List<string>();
                if (root.TryGetProperty("urlPrefixes", out var prefixesEl) && prefixesEl.ValueKind == JsonValueKind.Array)
                {
                    urlPrefixes.AddRange(prefixesEl.EnumerateArray()
                        .Select(p => p.GetString() ?? string.Empty)
                        .Where(p => !string.IsNullOrWhiteSpace(p)));
                }

                secrets.Add(new PluginSecret(key, label, consoleLinks, probeUrl, hosts, urlPrefixes));
            }
        }

        var style = root.TryGetProperty("style", out var st) && st.ValueKind == JsonValueKind.String
            ? st.GetString()
            : null;

        // 可选字段：给插件列表做区分用（没有也能正常加载）。
        var description = root.TryGetProperty("description", out var desc) && desc.ValueKind == JsonValueKind.String
            ? desc.GetString()
            : null;
        var icon = root.TryGetProperty("icon", out var iconEl) && iconEl.ValueKind == JsonValueKind.String
            ? iconEl.GetString()
            : null;

        // 可选字段：Segoe Fluent Icons 的码位（四位十六进制，如 "E787"）。
        // 宿主 chrome 一律用单色图标字形；emoji 只作为老插件的兼容回退（docs/design/40 §4）。
        var iconGlyphHex = root.TryGetProperty("iconGlyph", out var glyphEl) && glyphEl.ValueKind == JsonValueKind.String
            ? glyphEl.GetString()
            : null;

        // 可选字段：品牌主题（颜色单一来源，副屏 JS 与宿主托盘都读它）。
        var theme = ParseTheme(root);

        return new PluginManifest(
            id,
            name,
            version,
            apiVersion,
            entry,
            style,
            width,
            height,
            permissions,
            settings,
            secrets,
            description,
            icon,
            theme,
            iconGlyphHex,
            minWidth,
            minHeight);
    }

    /// <summary>
    /// 把 manifest 里的 <c>iconGlyph</c>（四位十六进制码位）转成真正的字符。
    /// </summary>
    /// <param name="hex">码位文本，如 <c>E787</c>。</param>
    /// <returns>单字符字符串；格式不对返回 null（调用方回退到 emoji / 首字）。</returns>
    public static string? GlyphFromHex(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex))
        {
            return null;
        }

        var text = hex.Trim();
        if (text.StartsWith("U+", StringComparison.OrdinalIgnoreCase))
        {
            text = text[2..];
        }

        if (text.Length != 4 || !ushort.TryParse(text, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out var code))
        {
            return null;
        }

        return ((char)code).ToString();
    }

    /// <summary>
    /// 解析 manifest 的 <c>theme.providers</c>（provider id → 品牌主题）。
    /// 颜色格式不对的条目直接丢掉（回落到默认色），不让整个插件拒载。
    /// </summary>
    private static IReadOnlyDictionary<string, TrayProviderTheme>? ParseTheme(JsonElement root)
    {
        if (!root.TryGetProperty("theme", out var themeEl) || themeEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        if (!themeEl.TryGetProperty("providers", out var providersEl) || providersEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var result = new Dictionary<string, TrayProviderTheme>(StringComparer.OrdinalIgnoreCase);

        foreach (var provider in providersEl.EnumerateObject())
        {
            if (provider.Value.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            var accent = provider.Value.TryGetProperty("accent", out var accentEl) && accentEl.ValueKind == JsonValueKind.String
                ? accentEl.GetString()
                : null;

            if (!TrayProviderTheme.IsValidHex(accent))
            {
                continue;
            }

            var name = provider.Value.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
                ? nameEl.GetString()
                : null;

            var accentTo = provider.Value.TryGetProperty("accentTo", out var accentToEl) && accentToEl.ValueKind == JsonValueKind.String
                ? accentToEl.GetString()
                : null;

            if (!TrayProviderTheme.IsValidHex(accentTo))
            {
                accentTo = null;
            }

            result[provider.Name] = new TrayProviderTheme(
                string.IsNullOrWhiteSpace(name) ? provider.Name : name!,
                accent!.Trim().ToUpperInvariant(),
                accentTo?.Trim().ToUpperInvariant());
        }

        return result.Count == 0 ? null : result;
    }

    private static string RequiredString(JsonElement root, string name)
    {
        if (root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
        {
            return v.GetString() ?? throw new PluginManifestException($"manifest 字段 {name} 为空。");
        }

        throw new PluginManifestException($"manifest 缺少必填字段：{name}");
    }
}
