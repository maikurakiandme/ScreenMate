namespace ScreenMate.Core.Settings;

/// <summary>
/// 副屏皮肤标识（官方皮肤目录）。
///
/// <para><b>皮肤</b>决定四个内置插件与卡片外壳的视觉语言，不改变任何插件功能与数据。
/// 标准皮肤是默认；<see cref="Cockpit" /> 是官方内容预设「舷窗」使用的驾驶舱皮肤
/// （docs/design/48-cockpit-skin.md）。未知值一律归一化为标准皮肤。</para>
/// </summary>
public static class DashboardSkins
{
    /// <summary>标准皮肤（默认，原有外观）。</summary>
    public const string Standard = "standard";

    /// <summary>驾驶舱皮肤（官方预设「舷窗」）。</summary>
    public const string Cockpit = "cockpit";

    /// <summary>归一化皮肤 id：空 / 未知 → 标准。</summary>
    public static string Normalize(string? skin)
    {
        if (string.Equals(skin?.Trim(), Cockpit, StringComparison.OrdinalIgnoreCase))
        {
            return Cockpit;
        }

        return Standard;
    }
}
