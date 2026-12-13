namespace ScreenMate.Core.Settings;

/// <summary>
/// 托管应用配置：把选中的应用「钉」在副屏上（2026-12-12 完全重做）。
///
/// <para><b>语义（用户设想）</b>：托管模式 = 让目标应用「自然记住自己打开在副屏」——
/// 托管模式开启期间，这些应用的所有窗口（含之后新开的）都在副屏上；
/// 取消托管后回到主屏。托管模式下副屏只显示这些应用（不显示挂件 / 壁纸），
/// 与接管模式<strong>互斥</strong>。</para>
///
/// <para><b>为什么重做</b>：旧实现是接管模式的附属（容器置顶 + RaiseTop 抢 z 序 +
/// 窗口守卫豁免），托管窗口与容器互搏 → 托管失效、托盘点击/右键无响应（真机 bug）。
/// 新模式不建容器、不置顶、不豁免守卫 —— 互搏的机制根本不存在。</para>
///
/// <para>兼容：旧字段（ProcessName / Title / Placement）保留可反序列化，
/// 启动时由 <see cref="Normalize" /> 迁移到 <see cref="ProcessNames" />。</para>
/// </summary>
public sealed class HostedAppSettings
{
    /// <summary>托管模式是否开启（与接管模式互斥）。</summary>
    public bool Enabled { get; set; }

    /// <summary>托管的应用列表（进程名，不含 .exe，大小写不敏感）。</summary>
    public List<string> ProcessNames { get; set; } = new();

    // ---- 以下为 v1 遗留字段（只留兼容反序列化，不再使用；见类注释）----

    /// <summary>遗留：旧版单应用的进程名。</summary>
    public string ProcessName { get; set; } = string.Empty;

    /// <summary>遗留：旧版窗口标题片段匹配。</summary>
    public string Title { get; set; } = string.Empty;

    /// <summary>遗留：旧版摆放方式。</summary>
    public HostedAppPlacement Placement { get; set; } = HostedAppPlacement.Full;

    /// <summary>
    /// 一次性迁移：旧版只有一个 <see cref="ProcessName" /> 时并进 <see cref="ProcessNames" />。
    /// 幂等（迁移过一次后 ProcessName 清空）。纯逻辑，有单测。
    /// </summary>
    public void Normalize()
    {
        var legacy = NormalizeProcessName(ProcessName);
        if (legacy.Length == 0)
        {
            return;
        }

        if (!ProcessNames.Any(p => string.Equals(NormalizeProcessName(p), legacy, StringComparison.OrdinalIgnoreCase)))
        {
            ProcessNames.Add(legacy);
        }

        ProcessName = string.Empty;
        Title = string.Empty;
    }

    /// <summary>进程名归一化：去掉 .exe 后缀与空白。</summary>
    public static string NormalizeProcessName(string? processName)
    {
        var name = (processName ?? string.Empty).Trim();
        return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name[..^4] : name;
    }
}

/// <summary>托管窗口在副屏上的摆放方式（v1 遗留；新版统一「保持大小挪过去」）。</summary>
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
