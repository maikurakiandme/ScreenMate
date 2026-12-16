namespace ScreenMate.App;

/// <summary>应用用到的目录与文件位置。</summary>
public sealed class AppPaths
{
    /// <param name="appDataRoot">
    /// 可选的 AppData 根目录覆盖（诊断探针用临时目录，不碰用户正在用的 web-data / 设置）。
    /// 为空 = <c>%APPDATA%\ScreenMate</c>。
    /// </param>
    public AppPaths(string? appDataRoot = null)
    {
        AppDataRoot = appDataRoot
            ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ScreenMate");

        WebRoot = Path.Combine(AppContext.BaseDirectory, "web");
        UserPluginsRoot = Path.Combine(AppDataRoot, "user-plugins");
        PluginSettingsRoot = Path.Combine(AppDataRoot, "plugin-settings");
        PluginStorageRoot = Path.Combine(AppDataRoot, "plugin-storage");
        SecretsRoot = Path.Combine(AppDataRoot, "secrets");
        WebDataRoot = Path.Combine(AppDataRoot, "web-data");
        TempRoot = Path.Combine(AppDataRoot, "tmp");
        LogDirectory = Path.Combine(AppDataRoot, "logs");
        SettingsFile = Path.Combine(AppDataRoot, "settings.json");
        PendingPluginInstallFile = Path.Combine(AppDataRoot, "pending-plugin-install.txt");
        WallpaperCacheRoot = Path.Combine(AppDataRoot, "wallpaper-cache");
        PluginMarketRoot = Path.Combine(AppDataRoot, "plugin-market");
        InstalledPluginsFile = Path.Combine(AppDataRoot, "installed-plugins.json");

        Directory.CreateDirectory(AppDataRoot);
        Directory.CreateDirectory(UserPluginsRoot);
        Directory.CreateDirectory(PluginSettingsRoot);
        Directory.CreateDirectory(PluginStorageRoot);
        Directory.CreateDirectory(SecretsRoot);
        Directory.CreateDirectory(WebDataRoot);
        Directory.CreateDirectory(TempRoot);
        Directory.CreateDirectory(LogDirectory);
        Directory.CreateDirectory(PluginMarketRoot);
    }

    /// <summary>%APPDATA%\ScreenMate</summary>
    public string AppDataRoot { get; }

    /// <summary>仪表盘前端资源（随包，虚拟主机 screenmate.local 指向它）。</summary>
    public string WebRoot { get; }

    /// <summary>用户插件目录（虚拟主机 screenmate.user.local 指向它）。</summary>
    public string UserPluginsRoot { get; }

    public string PluginSettingsRoot { get; }

    /// <summary>插件私有键值存储目录（ctx.storage，按插件分文件；规范 docs/design/42）。</summary>
    public string PluginStorageRoot { get; }

    /// <summary>插件密钥目录（DPAPI 密文，按插件分文件）。</summary>
    public string SecretsRoot { get; }

    /// <summary>仪表盘可读的宿主数据目录（只放 plugins.json 等运行时产物）。</summary>
    public string WebDataRoot { get; }

    /// <summary>暂存目录（插件解包/安装的中转区；刻意不放 user-plugins 下以免被当成插件）。</summary>
    public string TempRoot { get; }

    public string LogDirectory { get; }

    public string SettingsFile { get; }

    /// <summary>
    /// 待装插件包路径的转交文件（双击 <c>.ScreenMate</c> 时新实例写入、主实例读取安装）。
    /// </summary>
    public string PendingPluginInstallFile { get; }

    /// <summary>网络壁纸的本地缓存目录（下载后当文件夹壁纸轮播）。</summary>
    public string WallpaperCacheRoot { get; }

    /// <summary>插件市场缓存（index.json / blocklist.json / 下载的包；docs/research/11 §三）。</summary>
    public string PluginMarketRoot { get; }

    /// <summary>已安装插件的来源记录（installed-plugins.json：来源 / 版本 / sha256）。</summary>
    public string InstalledPluginsFile { get; }

    /// <summary>内置插件目录（随包，位于 WebRoot\plugins）。</summary>
    public string BuiltInPluginsRoot => Path.Combine(WebRoot, "plugins");

    /// <summary>插件模板目录（随包，位于程序目录 templates\plugin-template）。</summary>
    public string PluginTemplateRoot => Path.Combine(AppContext.BaseDirectory, "templates", "plugin-template");
}
