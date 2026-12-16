using System.Reflection;

namespace ScreenMate.App.Update;

/// <summary>更新相关配置与版本信息（集中一处，方便发布前改仓库地址）。</summary>
public static class UpdateConfiguration
{
    /// <summary>
    /// GitHub 仓库地址（完整 URL），客户端据此查更新。
    /// 注意：仓库地址需在正式发布前确认（见 docs/design/11-auto-update.md「待确认项」）。
    /// </summary>
    public const string Repository = "https://github.com/maikurakiandme/ScreenMate";

    /// <summary>
    /// 插件市场索引地址（公开仓库 <c>ScreenMate-Plugins</c> 的 main 分支 raw 直链）。
    /// 客户端只读静态文件 + Release 直链，不碰 GitHub API（docs/research/11 §一）。
    /// </summary>
    public const string PluginMarketIndexUrl =
        "https://raw.githubusercontent.com/maikurakiandme/ScreenMate-Plugins/main/index.json";

    /// <summary>插件市场下架名单（同仓库，与 index.json 同目录）。</summary>
    public const string PluginMarketBlocklistUrl =
        "https://raw.githubusercontent.com/maikurakiandme/ScreenMate-Plugins/main/blocklist.json";

    /// <summary>两次检查之间的最小间隔（GitHub API 未认证限流 60 次/小时/IP）。</summary>
    public static readonly TimeSpan MinimumCheckInterval = TimeSpan.FromMinutes(10);

    /// <summary>
    /// 「检查更新」的等待上限。Velopack 的 HTTP 不设超时（实测挂过 12 分钟），
    /// 不给上限「关于」页就永远转圈（docs/design/11 §五）。
    /// </summary>
    public static readonly TimeSpan CheckTimeout = TimeSpan.FromSeconds(30);

    /// <summary>当前应用版本（取程序集元数据，去掉 SourceLink 追加的 +commit 后缀）。</summary>
    public static string CurrentVersion { get; } = ResolveVersion();

    private static string ResolveVersion()
    {
        var assembly = typeof(UpdateConfiguration).Assembly;
        var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (!string.IsNullOrWhiteSpace(informational))
        {
            // 形如 "1.0.0+6b13102e..." → "1.0.0"
            var plus = informational.IndexOf('+');
            var cleaned = plus > 0 ? informational[..plus] : informational;
            if (Core.Update.SemanticVersion.TryParse(cleaned, out var parsed))
            {
                return parsed.ToString();
            }

            return cleaned;
        }

        return assembly.GetName().Version?.ToString(3) ?? "0.0.0";
    }
}
