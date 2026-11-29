namespace ScreenMate.App;

/// <summary>应用用到的目录与文件位置。</summary>
public sealed class AppPaths
{
    public AppPaths()
    {
        AppDataRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "ScreenMate");

        WebRoot = Path.Combine(AppContext.BaseDirectory, "web");
        UserPluginsRoot = Path.Combine(AppDataRoot, "user-plugins");
        PluginSettingsRoot = Path.Combine(AppDataRoot, "plugin-settings");
        SecretsRoot = Path.Combine(AppDataRoot, "secrets");
        WebDataRoot = Path.Combine(AppDataRoot, "web-data");
        TempRoot = Path.Combine(AppDataRoot, "tmp");
        LogDirectory = Path.Combine(AppDataRoot, "logs");
        SettingsFile = Path.Combine(AppDataRoot, "settings.json");

        Directory.CreateDirectory(AppDataRoot);
        Directory.CreateDirectory(UserPluginsRoot);
        Directory.CreateDirectory(PluginSettingsRoot);
        Directory.CreateDirectory(SecretsRoot);
        Directory.CreateDirectory(WebDataRoot);
        Directory.CreateDirectory(TempRoot);
        Directory.CreateDirectory(LogDirectory);
    }

    /// <summary>%APPDATA%\ScreenMate</summary>
    public string AppDataRoot { get; }

    /// <summary>仪表盘前端资源（随包，虚拟主机 screenmate.local 指向它）。</summary>
    public string WebRoot { get; }

    /// <summary>用户插件目录（虚拟主机 screenmate.user.local 指向它）。</summary>
    public string UserPluginsRoot { get; }

    public string PluginSettingsRoot { get; }

    /// <summary>插件密钥目录（DPAPI 密文，按插件分文件）。</summary>
    public string SecretsRoot { get; }

    /// <summary>仪表盘可读的宿主数据目录（只放 plugins.json 等运行时产物）。</summary>
    public string WebDataRoot { get; }

    /// <summary>暂存目录（插件解包/安装的中转区；刻意不放 user-plugins 下以免被当成插件）。</summary>
    public string TempRoot { get; }

    public string LogDirectory { get; }

    public string SettingsFile { get; }

    /// <summary>内置插件目录（随包，位于 WebRoot\plugins）。</summary>
    public string BuiltInPluginsRoot => Path.Combine(WebRoot, "plugins");

    /// <summary>插件模板目录（随包，位于程序目录 templates\plugin-template）。</summary>
    public string PluginTemplateRoot => Path.Combine(AppContext.BaseDirectory, "templates", "plugin-template");

    /// <summary>示例插件目录（随包，位于程序目录 examples\plugins；设置页可一键安装）。</summary>
    public string ExamplesPluginsRoot => Path.Combine(AppContext.BaseDirectory, "examples", "plugins");
}
