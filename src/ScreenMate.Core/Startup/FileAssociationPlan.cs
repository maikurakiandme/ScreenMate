namespace ScreenMate.Core.Startup;

/// <summary>
/// 一条文件关联注册表项（键路径相对于 <c>HKCU\Software\Classes</c>，值 = 默认值）。
/// </summary>
/// <param name="KeyPath">键路径（如 <c>.ScreenMate</c> 或 <c>ScreenMate.Plugin\shell\open\command</c>）。</param>
/// <param name="Value">该键的默认值。</param>
public sealed record FileAssociationEntry(string KeyPath, string Value);

/// <summary>
/// 插件专有格式 <c>.ScreenMate</c> 的文件关联计划（纯逻辑：算出「写哪些注册表项」，有单测）。
///
/// <para><b>格式是什么</b>：还是 zip 容器（manifest.json 在包根），只是后缀专有 ——
/// 资源管理器能按关联显示应用图标、双击即装。写注册表由 App 层执行
/// （<c>App/Interop/FileAssociationRegistrar</c>），只写 <b>HKCU\Software\Classes</b>
/// （当前用户、无需管理员；2026-12-12 用户确认「启动时自动注册」）。</para>
///
/// <para>命令用 <c>--install-plugin "%1"</c> 唤起：已有实例在跑时转交它安装
/// （单写者，避免两个进程并发写插件目录），没有实例时自己启动后装。</para>
/// </summary>
public static class FileAssociationPlan
{
    /// <summary>插件包专有扩展名。</summary>
    public const string Extension = ".ScreenMate";

    /// <summary>ProgID（扩展名的人类可读类型名）。</summary>
    public const string ProgId = "ScreenMate.Plugin";

    /// <summary>双击安装用的命令行参数。</summary>
    public const string InstallArgument = "--install-plugin";

    /// <summary>
    /// 计算注册表项。
    /// </summary>
    /// <param name="executablePath">ScreenMate.App.exe 的完整路径（图标与命令都指向它）。</param>
    /// <returns>注册表项列表（执行层逐条写 HKCU\Software\Classes）。</returns>
    public static IReadOnlyList<FileAssociationEntry> Build(string executablePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(executablePath);

        // 带空格的路径必须整体加引号，否则 shell 按空格拆参数。
        var quoted = $"\"{executablePath}\"";

        return new List<FileAssociationEntry>
        {
            new(Extension, ProgId),
            new(ProgId, "ScreenMate 插件包"),
            new($@"{ProgId}\DefaultIcon", $"{quoted},0"),
            new($@"{ProgId}\shell\open\command", $"{quoted} {InstallArgument} \"%1\""),
        };
    }
}
