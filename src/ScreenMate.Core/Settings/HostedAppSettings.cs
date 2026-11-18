namespace ScreenMate.Core.Settings;

/// <summary>托管窗口在副屏上的摆放方式。</summary>
public enum HostedAppPlacement
{
    /// <summary>铺满整块副屏。</summary>
    Full,

    /// <summary>副屏左半边。</summary>
    LeftHalf,

    /// <summary>副屏右半边。</summary>
    RightHalf,

    /// <summary>副屏上半边。</summary>
    TopHalf,

    /// <summary>副屏下半边。</summary>
    BottomHalf,
}

/// <summary>
/// 宿主应用配置：把某个第三方应用窗口托管到副屏上显示。
/// 选窗方式 = 手动捕获当前前台窗口（进程名 + 可选标题片段），见 docs/design/09-multi-display-and-hosted-app.md。
/// </summary>
public sealed class HostedAppSettings
{
    /// <summary>是否启用托管。</summary>
    public bool Enabled { get; set; }

    /// <summary>目标进程名（不含 .exe，大小写不敏感）。</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>标题包含的片段（空 = 不限标题）。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>在副屏上的摆放方式。</summary>
    public HostedAppPlacement Placement { get; set; } = HostedAppPlacement.Full;
}
