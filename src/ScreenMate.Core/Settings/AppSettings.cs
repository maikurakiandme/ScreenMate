namespace ScreenMate.Core.Settings;

/// <summary>
/// 应用设置（%APPDATA%\ScreenMate\settings.json）。
/// 字段只增不删不改语义（兼容约定见 docs/design/02-plugin-api-v1.md「版本与兼容」）。
/// </summary>
public sealed class AppSettings
{
    public bool StartWithWindows { get; set; }

    /// <summary>仪表盘网格列数（设计决议：v1 固定 4 列）。</summary>
    public int DashboardColumns { get; set; } = 4;

    /// <summary>过界手势修饰键（设计决议：默认 Alt，长按解锁、松开裁回）。</summary>
    public string GestureModifier { get; set; } = "Alt";

    /// <summary>紧急恢复热键（任何状态强制回 Normal）。</summary>
    public string EmergencyHotkey { get; set; } = "Ctrl+Alt+M";

    /// <summary>插件 net.fetch 网络代理总开关。</summary>
    public bool NetProxyEnabled { get; set; } = true;
}
