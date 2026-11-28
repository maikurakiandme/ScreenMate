using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScreenMate.App.Hosting;
using ScreenMate.Core.Display;
using ScreenMate.Core.Net;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Startup;
using ScreenMate.Core.Update;
using ScreenMate.Plugins;
using CheckBox = System.Windows.Controls.CheckBox;
using Button = System.Windows.Controls.Button;
using Orientation = System.Windows.Controls.Orientation;
using ComboBox = System.Windows.Controls.ComboBox;
using Control = System.Windows.Controls.Control;
using GroupBox = System.Windows.Controls.GroupBox;
using TextBox = System.Windows.Controls.TextBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;

namespace ScreenMate.App;

/// <summary>设置窗口需要的上下文（由组合根提供）。</summary>
public sealed class SettingsContext
{
    public required SettingsStore Store { get; init; }

    public required AppSettings Settings { get; init; }

    /// <summary>插件管理服务（导入 / 卸载 / 列表）。</summary>
    public required PluginService PluginService { get; init; }

    /// <summary>插件模板目录（供「打开模板目录」按钮用）。</summary>
    public required string PluginTemplatePath { get; init; }

    /// <summary>日志目录（错误提示里引用）。</summary>
    public required string LogDirectory { get; init; }

    public required PluginSettingsStore PluginStore { get; init; }

    /// <summary>插件密钥存储（DPAPI 密文；宿主代持，插件拿不到明文）。</summary>
    public required Core.Secrets.SecretStore Secrets { get; init; }

    public required Core.Startup.StartupService Startup { get; init; }

    public required string ExecutablePath { get; init; }

    /// <summary>当前可用的副屏列表（供副屏选择器使用）。</summary>
    public required Func<IReadOnlyList<DisplayInfo>> SecondaryScreens { get; init; }

    /// <summary>捕获当前前台窗口（返回进程名与标题；无前台窗口返回 null）。</summary>
    public required Func<(string ProcessName, string Title)?> CaptureForegroundWindow { get; init; }

    /// <summary>设置保存后由组合根执行（热键重注册、壁纸重载、仪表盘重载）。</summary>
    public required Action<AppSettings> OnSaved { get; init; }

    /// <summary>更新服务（供「关于」页签的检查更新使用）。</summary>
    public required IUpdateService Update { get; init; }
}

/// <summary>
/// 设置窗口：常规（列数/手势/热键/开机自启）、副屏内容（壁纸）、插件（启用开关 + 设置表单）。
/// </summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsContext _context;
    private readonly List<PluginControls> _pluginControls = new();

    public SettingsWindow(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        ColumnsBox.Items.Add(2);
        ColumnsBox.Items.Add(3);
        ColumnsBox.Items.Add(4);

        WallpaperIntervalBox.Items.Add(10);
        WallpaperIntervalBox.Items.Add(30);
        WallpaperIntervalBox.Items.Add(60);
        WallpaperIntervalBox.Items.Add(300);
        WallpaperIntervalBox.Items.Add(600);

        WallpaperOrderBox.Items.Add("顺序");
        WallpaperOrderBox.Items.Add("随机");

        WallpaperFitBox.Items.Add("填满（裁切）");
        WallpaperFitBox.Items.Add("完整（留边）");

        HostedPlacementBox.Items.Add("铺满副屏");
        HostedPlacementBox.Items.Add("左半屏");
        HostedPlacementBox.Items.Add("右半屏");
        HostedPlacementBox.Items.Add("上半屏");
        HostedPlacementBox.Items.Add("下半屏");

        LoadSettings();
        BuildPluginPanel();
        RefreshSceneList();
        RefreshScheduleList();
        SceneHint.Text = "场景 = 一组内容预设（显示哪些插件 + 顺序 + 壁纸 + 列数）。" +
            "把当前窗口里的设置存成场景后，托盘右键「场景」一键切换；「应用此场景」会保存并关闭本窗口。";
        ScheduleHint.Text = "到点自动切换场景（如 09:00 工作、18:00 休息）。" +
            "改动保存后立即生效；手动切换的场景在下一个规则时间点前保持有效（不会被抢回）。";

        VersionText.Text = _context.Update.CurrentVersion;
        UpdateSourceText.Text = _context.Update.SourceDescription;
        UpdateStatusText.Text = _context.Update.CanCheckForUpdates
            ? "点击「检查更新」查询最新版本。"
            : "当前不是安装版（例如从目录直接运行），无法检查更新。";
    }

    private void LoadSettings()
    {
        var settings = _context.Settings;

        ColumnsBox.SelectedItem = settings.DashboardColumns;
        GestureBox.Text = settings.GestureModifier;
        HotkeyBox.Text = settings.EmergencyHotkey;
        StartupBox.IsChecked = _context.Startup.IsEnabled();

        WallpaperPathBox.Text = settings.WallpaperPath;
        if (!WallpaperIntervalBox.Items.Contains(settings.WallpaperIntervalSeconds))
        {
            WallpaperIntervalBox.Items.Add(settings.WallpaperIntervalSeconds);
        }

        WallpaperIntervalBox.SelectedItem = settings.WallpaperIntervalSeconds;
        WallpaperOrderBox.SelectedIndex = settings.WallpaperOrder == WallpaperOrder.Random ? 1 : 0;
        WallpaperFitBox.SelectedIndex = settings.WallpaperFit == WallpaperFit.Contain ? 1 : 0;

        HintText.Text = "过界手势：按住修饰键解锁光标，松开立即裁回主屏。"
            + "紧急恢复热键在任何状态下强制回到正常模式。";
        UpdateWallpaperHint();
        RefreshSecondaryScreens();
        RefreshHostedApp();
    }

    // ---- 副屏选择器与宿主应用（docs/design/09-multi-display-and-hosted-app.md）----

    /// <summary>刷新副屏列表（设置窗口可能被反复打开，显示器拓扑会变）。</summary>
    public void RefreshSecondaryScreens()
    {
        var current = _context.Settings.SecondaryScreenId;
        SecondaryScreenBox.Items.Clear();
        SecondaryScreenBox.Items.Add(new ComboBoxItem { Content = "自动（第一块副屏）", Tag = string.Empty });

        foreach (var screen in _context.SecondaryScreens())
        {
            SecondaryScreenBox.Items.Add(new ComboBoxItem
            {
                Content = screen.Label,
                Tag = screen.Id,
            });
        }

        var match = SecondaryScreenBox.Items
            .OfType<ComboBoxItem>()
            .FirstOrDefault(i => string.Equals(i.Tag as string, current, StringComparison.OrdinalIgnoreCase));
        SecondaryScreenBox.SelectedItem = match ?? SecondaryScreenBox.Items[0];

        var count = _context.SecondaryScreens().Count;
        SecondaryScreenHint.Text = count == 0
            ? "当前没有检测到副屏（开发模式下可用托盘「开发：模拟副屏」）。"
            : $"检测到 {count} 块副屏。接管模式只接管选中的这一块，其余副屏保持正常桌面。";
    }

    private void OnRefreshDisplays(object sender, RoutedEventArgs e) => RefreshSecondaryScreens();

    private void RefreshHostedApp()
    {
        var hosted = _context.Settings.HostedApp;
        HostedEnabledBox.IsChecked = hosted.Enabled;
        HostedProcessBox.Text = hosted.ProcessName;
        HostedTitleBox.Text = hosted.Title;
        HostedPlacementBox.SelectedIndex = (int)hosted.Placement;

        UpdateHostedHint();
    }

    private void UpdateHostedHint()
    {
        var hosted = _context.Settings.HostedApp;
        if (string.IsNullOrWhiteSpace(hosted.ProcessName))
        {
            HostedHint.Text = "还没选目标应用：先切到那个应用的窗口，再点「捕获当前窗口」。";
            return;
        }

        var name = hosted.ProcessName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? hosted.ProcessName
            : hosted.ProcessName + ".exe";
        HostedHint.Text = $"接管模式启用时，把 {name}"
            + (string.IsNullOrWhiteSpace(hosted.Title) ? string.Empty : $"（标题包含「{hosted.Title}」）")
            + " 的窗口搬到副屏；退出接管后自动还原。副屏上的应用需要长按过界手势键才能点击。";
    }

    private void OnCaptureHostedWindow(object sender, RoutedEventArgs e)
    {
        var captured = _context.CaptureForegroundWindow();
        if (captured is null)
        {
            System.Windows.MessageBox.Show(
                this,
                "没抓到前台窗口。请先切到目标应用的窗口（不要停在设置窗口上），再点一次「捕获当前窗口」。",
                "捕获窗口",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        HostedEnabledBox.IsChecked = true;
        HostedProcessBox.Text = captured.Value.ProcessName;
        HostedTitleBox.Text = captured.Value.Title;
        UpdateHostedHint();
    }

    private void BuildPluginPanel()
    {
        _pluginControls.Clear();
        PluginsPanel.Children.Clear();

        var disabled = new HashSet<string>(_context.Settings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);
        var plugins = _context.PluginService.ListAll();

        if (plugins.Count == 0)
        {
            PluginsPanel.Children.Add(new TextBlock
            {
                Text = "没有找到插件。",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
            PluginHint.Text = "点「导入插件（zip）…」装一个插件试试。";
            return;
        }

        for (var index = 0; index < plugins.Count; index++)
        {
            var plugin = plugins[index];
            var position = index;

            var group = new GroupBox { Margin = new Thickness(0, 0, 0, 10) };

            var header = new StackPanel { Orientation = Orientation.Horizontal };
            header.Children.Add(new TextBlock
            {
                Text = $"{plugin.Name}（{plugin.Id}）v{plugin.Version}",
                VerticalAlignment = VerticalAlignment.Center,
            });

            var upButton = new Button { Content = "上移", Width = 50, Margin = new Thickness(10, 0, 0, 0) };
            var downButton = new Button { Content = "下移", Width = 50, Margin = new Thickness(6, 0, 0, 0) };
            var uninstallButton = new Button { Content = "卸载", Width = 50, Margin = new Thickness(6, 0, 0, 0) };

            upButton.Click += (_, _) => MovePlugin(position, -1);
            downButton.Click += (_, _) => MovePlugin(position, 1);
            uninstallButton.Click += (_, _) => UninstallPlugin(plugin);

            if (plugin.IsBuiltIn)
            {
                uninstallButton.IsEnabled = false;
                uninstallButton.ToolTip = "内置插件随包发布，不能卸载。";
            }
            else
            {
                uninstallButton.ToolTip = "删除插件目录与它的设置。";
            }

            header.Children.Add(upButton);
            header.Children.Add(downButton);
            header.Children.Add(uninstallButton);
            group.Header = header;

            var panel = new StackPanel { Margin = new Thickness(10, 6, 10, 10) };

            var enabled = new CheckBox { Content = "启用", IsChecked = !disabled.Contains(plugin.Id), Margin = new Thickness(0, 0, 0, 4) };
            panel.Children.Add(enabled);

            var controls = new PluginControls
            {
                Descriptor = plugin,
                Enabled = enabled,
                Group = group,
                UpButton = upButton,
                DownButton = downButton,
            };

            foreach (var setting in plugin.Schema)
            {
                plugin.Settings.TryGetValue(setting.Key, out var value);
                panel.Children.Add(BuildField(setting, value, controls));
            }

            foreach (var secret in plugin.Secrets)
            {
                panel.Children.Add(BuildSecretField(plugin, secret, controls));
            }

            group.Content = panel;
            PluginsPanel.Children.Add(group);
            _pluginControls.Add(controls);
        }

        UpdateOrderButtons();
        PluginHint.Text = "取消勾选「启用」即可停用插件；上移/下移调整副屏上的顺序；设置改动保存后立即重载副屏内容。"
            + "需要 API Key 的插件在下方填写：Key 由本机 DPAPI 加密保存，插件本身拿不到明文（只拿得到查询结果）。";
    }

    /// <summary>上移/下移：交换相邻插件的位置（保留各插件已填好的设置）。</summary>
    private void MovePlugin(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= _pluginControls.Count)
        {
            return;
        }

        (_pluginControls[index], _pluginControls[target]) = (_pluginControls[target], _pluginControls[index]);
        RefreshPluginOrder();
    }

    /// <summary>按当前列表顺序重排面板（元素复用，不丢用户已填的设置）。</summary>
    private void RefreshPluginOrder()
    {
        PluginsPanel.Children.Clear();
        foreach (var controls in _pluginControls)
        {
            PluginsPanel.Children.Add(controls.Group);
        }

        UpdateOrderButtons();
    }

    private void UpdateOrderButtons()
    {
        for (var i = 0; i < _pluginControls.Count; i++)
        {
            _pluginControls[i].UpButton.IsEnabled = i > 0;
            _pluginControls[i].DownButton.IsEnabled = i < _pluginControls.Count - 1;
        }
    }

    private void OnOpenTemplateFolder(object sender, RoutedEventArgs e)
    {
        var path = _context.PluginTemplatePath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            System.Windows.MessageBox.Show(
                this,
                $"找不到插件模板目录：{path}",
                "ScreenMate",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = path,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"打开模板目录失败：{ex.Message}\n\n路径：{path}",
                "ScreenMate",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
    }

    private void OnImportPluginZip(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择插件包",
            Filter = "插件包|*.zip|所有文件|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) != true)
        {
            return;
        }

        var result = _context.PluginService.ImportZip(dialog.FileName);
        if (!result.Success)
        {
            System.Windows.MessageBox.Show(
                this,
                result.Message,
                "导入插件失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        BuildPluginPanel();
    }

    private void OnImportPluginDirectory(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择插件目录（里面应有 manifest.json）",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };

        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK)
        {
            return;
        }

        var result = _context.PluginService.ImportDirectory(dialog.SelectedPath);
        if (!result.Success)
        {
            System.Windows.MessageBox.Show(
                this,
                result.Message,
                "导入插件失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        BuildPluginPanel();
    }

    private void UninstallPlugin(PluginDescriptor plugin)
    {
        if (plugin.IsBuiltIn)
        {
            System.Windows.MessageBox.Show(
                this,
                "内置插件随包发布，不能卸载。",
                "ScreenMate",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            this,
            $"确定卸载插件「{plugin.Name}」（{plugin.Id}）？\n\n插件目录与它的设置会被删除，此操作不可撤销。",
            "卸载插件",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        if (!_context.PluginService.Uninstall(plugin.Id, out var message))
        {
            System.Windows.MessageBox.Show(
                this,
                message,
                "卸载失败",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return;
        }

        BuildPluginPanel();
    }

    /// <summary>
    /// 密钥输入块：掩码输入 + 显示/隐藏 + 打开控制台 + 测试连接 + 清除。
    /// 明文只在用户粘贴的那一瞬间存在输入框里；保存时进 DPAPI 密文文件，不进 plugin-settings。
    /// </summary>
    private UIElement BuildSecretField(PluginDescriptor plugin, PluginSecret secret, PluginControls controls)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        stack.Children.Add(new TextBlock { Text = secret.Label, FontWeight = FontWeights.SemiBold });

        var status = new TextBlock
        {
            Foreground = System.Windows.Media.Brushes.Gray,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 2, 0, 0),
        };

        var passwordBox = new PasswordBox { MinWidth = 220, VerticalAlignment = VerticalAlignment.Center };
        var plainBox = new TextBox { MinWidth = 220, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
        var showBox = new CheckBox { Content = "显示", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };

        var showing = false;
        passwordBox.PasswordChanged += (_, _) =>
        {
            if (!showing)
            {
                plainBox.Text = passwordBox.Password;
            }
        };

        plainBox.TextChanged += (_, _) =>
        {
            if (showing)
            {
                passwordBox.Password = plainBox.Text;
            }
        };

        showBox.Checked += (_, _) =>
        {
            showing = true;
            plainBox.Text = passwordBox.Password;
            passwordBox.Visibility = Visibility.Collapsed;
            plainBox.Visibility = Visibility.Visible;
        };

        showBox.Unchecked += (_, _) =>
        {
            showing = false;
            passwordBox.Password = plainBox.Text;
            plainBox.Visibility = Visibility.Collapsed;
            passwordBox.Visibility = Visibility.Visible;
        };

        var inputRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        inputRow.Children.Add(passwordBox);
        inputRow.Children.Add(plainBox);
        inputRow.Children.Add(showBox);
        stack.Children.Add(inputRow);

        var buttonRow = new WrapPanel { Margin = new Thickness(0, 6, 0, 0) };

        foreach (var link in secret.ConsoleLinks)
        {
            var consoleButton = new Button { Content = link.Label, Width = 92, Margin = new Thickness(0, 0, 6, 0) };
            consoleButton.Click += (_, _) => OpenConsole(link, status);
            buttonRow.Children.Add(consoleButton);
        }

        var testButton = new Button { Content = "测试连接", Width = 80, Margin = new Thickness(0, 0, 6, 0) };
        testButton.Click += async (_, _) => await TestSecretAsync(plugin, secret, passwordBox.Password, status);
        buttonRow.Children.Add(testButton);

        var clearButton = new Button { Content = "清除", Width = 56 };
        clearButton.Click += (_, _) => ClearSecret(plugin, secret, passwordBox, plainBox, status);
        buttonRow.Children.Add(clearButton);

        stack.Children.Add(buttonRow);
        stack.Children.Add(status);

        RefreshSecretStatus(plugin, secret, status);

        controls.Secrets[secret.Key] = new SecretControls
        {
            Secret = secret,
            PasswordBox = passwordBox,
            PlainBox = plainBox,
            Status = status,
        };

        return stack;
    }

    private void RefreshSecretStatus(PluginDescriptor plugin, PluginSecret secret, TextBlock status)
    {
        var metadata = _context.Secrets.GetMetadata(plugin.Id, new[] { secret.Key });
        var meta = metadata.FirstOrDefault();
        status.Text = meta is { Configured: true }
            ? $"已配置（{meta.UpdatedAt?.ToLocalTime():yyyy-MM-dd HH:mm} 保存，本机 DPAPI 加密）。留空输入框 = 不改动。"
            : "未配置。到控制台复制 Key 粘贴到这里，点「保存」生效。";
    }

    private void OpenConsole(PluginConsoleLink link, TextBlock status)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = link.Url,
                UseShellExecute = true,
            });
            status.Text = "已在浏览器打开控制台。登录后复制 Key 粘贴到输入框，再点「保存」。";
        }
        catch (Exception ex)
        {
            status.Text = $"打开控制台失败：{ex.Message}";
        }
    }

    private void ClearSecret(PluginDescriptor plugin, PluginSecret secret, PasswordBox passwordBox, TextBox plainBox, TextBlock status)
    {
        try
        {
            _context.Secrets.Delete(plugin.Id, secret.Key);
            passwordBox.Password = string.Empty;
            plainBox.Text = string.Empty;
            RefreshSecretStatus(plugin, secret, status);
        }
        catch (Exception ex)
        {
            status.Text = $"清除失败：{ex.Message}";
        }
    }

    /// <summary>测试连接：用该密钥请求 manifest 里的探测地址（宿主直接发，不经过插件）。</summary>
    private async Task TestSecretAsync(PluginDescriptor plugin, PluginSecret secret, string typed, TextBlock status)
    {
        if (!_context.Settings.NetProxyEnabled)
        {
            status.Text = "网络代理已关闭（设置 → 常规里可开启），无法测试。";
            return;
        }

        if (string.IsNullOrWhiteSpace(secret.ProbeUrl))
        {
            status.Text = "这个密钥没有配置测试地址。";
            return;
        }

        var value = typed;
        if (string.IsNullOrWhiteSpace(value))
        {
            if (!_context.Secrets.TryGet(plugin.Id, secret.Key, out value))
            {
                status.Text = "还没填 Key，也没有已保存的密钥。";
                return;
            }
        }

        status.Text = "测试中…";

        try
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["Authorization"] = "Bearer " + value,
            };

            var proxy = new NetProxy();
            var response = await proxy.FetchAsync(new NetFetchRequest(secret.ProbeUrl!, "GET", headers, null, 15000));

            if (response.Ok)
            {
                // 业务错误：MiniMax 对无效 Key 返回 HTTP 200 + base_resp.status_code=1004，
                // 不看响应体就会把假 Key 判成「测试通过」。
                var businessError = ReadBusinessError(response.Body);
                status.Text = businessError is null
                    ? "测试通过：服务端已接受这个 Key。"
                    : "Key 无效或与区域不匹配：" + businessError;
                return;
            }

            status.Text = response.Status switch
            {
                401 or 403 => "Key 无效或与地区不匹配（检查 Key 和区域设置）。",
                404 => "接口地址不存在（该厂商可能改了地址）。",
                _ => $"测试失败：HTTP {response.Status} {response.Error}",
            };
        }
        catch (Exception ex)
        {
            status.Text = $"测试失败：{ex.Message}";
        }
    }

    private static UIElement BuildField(PluginSetting setting, JsonElement value, PluginControls controls)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        stack.Children.Add(new TextBlock { Text = setting.Label });

        Control field;
        if (setting.IsBoolean)
        {
            var box = new CheckBox { IsChecked = value.ValueKind == JsonValueKind.True };
            field = box;
        }
        else if (setting.IsSelect)
        {
            var combo = new ComboBox();
            foreach (var option in setting.Options)
            {
                combo.Items.Add(option);
            }

            var current = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            combo.SelectedItem = current ?? (setting.Options.Count > 0 ? setting.Options[0] : null);
            field = combo;
        }
        else if (setting.IsNumber)
        {
            var box = new TextBox
            {
                Text = value.ValueKind == JsonValueKind.Number ? value.GetDouble().ToString("0.##") : string.Empty,
            };
            field = box;
        }
        else
        {
            var box = new TextBox { Text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty };
            field = box;
        }

        stack.Children.Add(field);
        controls.Fields[setting.Key] = (field, setting);
        return stack;
    }

    private void OnPickWallpaperFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择壁纸图片、视频或网页",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|网页文件|*.html;*.htm|视频文件|*.mp4;*.webm;*.m4v|所有文件|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(this) == true)
        {
            WallpaperPathBox.Text = dialog.FileName;
            UpdateWallpaperHint();
        }
    }

    private void OnPickWallpaperFolder(object sender, RoutedEventArgs e)
    {
        using var dialog = new System.Windows.Forms.FolderBrowserDialog
        {
            Description = "选择壁纸图片文件夹",
            UseDescriptionForTitle = true,
            ShowNewFolderButton = false,
        };

        if (dialog.ShowDialog() == System.Windows.Forms.DialogResult.OK)
        {
            WallpaperPathBox.Text = dialog.SelectedPath;
            UpdateWallpaperHint();
        }
    }

    private void UpdateWallpaperHint()
    {
        var path = WallpaperPathBox.Text.Trim();
        if (path.Length == 0)
        {
            WallpaperHint.Text = "未设置壁纸（副屏只显示插件）。";
            return;
        }

        // 网页壁纸：http(s):// 开头，多个地址用空格分隔（按轮播间隔切换）。
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var count = path.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            WallpaperHint.Text = $"网页壁纸：{count} 个地址" + (count > 1 ? "（按轮播间隔切换）" : string.Empty)
                + "。注意：禁止嵌入的站点会显示空白；http 页面可能被浏览器按混合内容拦截。";
            return;
        }

        if (File.Exists(path))
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is ".html" or ".htm")
            {
                WallpaperHint.Text = $"本地网页：{Path.GetFileName(path)}";
                return;
            }

            var isVideo = extension is ".mp4" or ".webm" or ".m4v";
            WallpaperHint.Text = isVideo
                ? $"单视频：{Path.GetFileName(path)}（循环播放，页内硬解）"
                : $"单图：{Path.GetFileName(path)}";
            return;
        }

        if (Directory.Exists(path))
        {
            var images = Directory
                .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .Count(f => f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".webp", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".bmp", StringComparison.OrdinalIgnoreCase));
            var videos = Directory
                .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .Count(f => f.EndsWith(".mp4", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".webm", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".m4v", StringComparison.OrdinalIgnoreCase));
            var pages = Directory
                .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .Count(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
            WallpaperHint.Text = $"文件夹轮播：{images} 张图片、{videos} 个视频、{pages} 个网页。";
            return;
        }

        WallpaperHint.Text = "路径不存在。";
    }

    /// <summary>把窗口里的控件值写回 _context.Settings（保存与场景快照共用）。</summary>
    private void CaptureSettingsFromUi()
    {
        var settings = _context.Settings;

        settings.DashboardColumns = ColumnsBox.SelectedItem is int columns ? columns : 4;
        settings.GestureModifier = string.IsNullOrWhiteSpace(GestureBox.Text) ? "Alt" : GestureBox.Text.Trim();
        settings.EmergencyHotkey = string.IsNullOrWhiteSpace(HotkeyBox.Text) ? "Ctrl+Alt+M" : HotkeyBox.Text.Trim();
        settings.WallpaperPath = WallpaperPathBox.Text.Trim();
        settings.WallpaperIntervalSeconds = WallpaperIntervalBox.SelectedItem is int interval ? interval : 30;
        settings.WallpaperOrder = WallpaperOrderBox.SelectedIndex == 1 ? WallpaperOrder.Random : WallpaperOrder.Sequential;
        settings.WallpaperFit = WallpaperFitBox.SelectedIndex == 1 ? WallpaperFit.Contain : WallpaperFit.Cover;

        var disabled = new List<string>();
        foreach (var plugin in _pluginControls)
        {
            if (plugin.Enabled.IsChecked != true)
            {
                disabled.Add(plugin.Descriptor.Id);
            }
        }

        settings.DisabledPlugins = disabled;
        settings.PluginOrder = _pluginControls.Select(c => c.Descriptor.Id).ToList();

        // 副屏选择（空 = 自动取第一块副屏）。
        settings.SecondaryScreenId = SecondaryScreenBox.SelectedItem is ComboBoxItem screen
            ? screen.Tag as string ?? string.Empty
            : string.Empty;

        // 宿主应用。
        settings.HostedApp = new HostedAppSettings
        {
            Enabled = HostedEnabledBox.IsChecked == true,
            ProcessName = HostedProcessBox.Text.Trim(),
            Title = HostedTitleBox.Text.Trim(),
            Placement = (HostedAppPlacement)Math.Max(0, HostedPlacementBox.SelectedIndex),
        };
    }

    /// <summary>
    /// 从响应体里找业务层错误（HTTP 200 但其实失败）。
    /// MiniMax：{"base_resp":{"status_code":1004,"status_msg":"login fail: ..."}}；
    /// MiMo：{"error":{"message":"Invalid API key.","code":"invalid_api_key"}}。
    /// </summary>
    private static string? ReadBusinessError(string body)
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(body);
            var root = doc.RootElement;

            if (root.TryGetProperty("base_resp", out var baseResp)
                && baseResp.TryGetProperty("status_code", out var code)
                && code.ValueKind == System.Text.Json.JsonValueKind.Number
                && code.GetInt32() != 0)
            {
                var message = baseResp.TryGetProperty("status_msg", out var msg)
                    ? msg.GetString()
                    : null;
                return string.IsNullOrWhiteSpace(message) ? $"status_code={code.GetInt32()}" : message;
            }

            if (root.TryGetProperty("error", out var error) && error.ValueKind == System.Text.Json.JsonValueKind.Object)
            {
                var message = error.TryGetProperty("message", out var em) ? em.GetString() : null;
                if (!string.IsNullOrWhiteSpace(message))
                {
                    return message;
                }
            }

            if (root.TryGetProperty("success", out var success)
                && success.ValueKind == System.Text.Json.JsonValueKind.False)
            {
                var message = root.TryGetProperty("message", out var sm)
                    ? sm.GetString()
                    : root.TryGetProperty("msg", out var msg2) ? msg2.GetString() : null;
                return string.IsNullOrWhiteSpace(message) ? "服务端返回失败。" : message;
            }

            return null;
        }
        catch (System.Text.Json.JsonException)
        {
            // 不是 JSON：视为无法判定，不阻断测试。
            return null;
        }
    }

    /// <summary>插件设置项的值（表单字段 → 插件设置存储）。</summary>
    private void SavePluginSettingValues()
    {
        foreach (var plugin in _pluginControls)
        {
            var values = new Dictionary<string, JsonElement>();
            foreach (var (key, (control, setting)) in plugin.Fields)
            {
                values[key] = ToJson(control, setting);
            }

            _context.PluginStore.Save(plugin.Descriptor.Id, values);
        }
    }

    /// <summary>
    /// 写入插件密钥：只有输入框里**有内容**才写（留空 = 不改动已保存的密钥）。
    /// 写入走 DPAPI 加密，落在 %APPDATA%\ScreenMate\secrets\，不进 plugin-settings。
    /// </summary>
    private void SavePluginSecrets()
    {
        foreach (var plugin in _pluginControls)
        {
            foreach (var (key, secret) in plugin.Secrets)
            {
                var value = secret.PasswordBox.Password;
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                _context.Secrets.Set(plugin.Descriptor.Id, key, value);
                secret.PasswordBox.Password = string.Empty;
                secret.PlainBox.Text = string.Empty;
                RefreshSecretStatus(plugin.Descriptor, secret.Secret, secret.Status);
            }
        }
    }

    /// <summary>当前窗口里启用的插件 id（按显示顺序）。</summary>
    private List<string> EnabledPluginIdsInUiOrder()
        => _pluginControls
            .Where(c => c.Enabled.IsChecked == true)
            .Select(c => c.Descriptor.Id)
            .ToList();

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var settings = _context.Settings;

        try
        {
            CaptureSettingsFromUi();
            SavePluginSettingValues();
            SavePluginSecrets();
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"保存失败：{ex.Message}\n\n日志目录：{_context.LogDirectory}",
                "ScreenMate",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        // 开机自启
        try
        {
            var wanted = StartupBox.IsChecked == true;
            if (wanted != _context.Startup.IsEnabled())
            {
                if (wanted)
                {
                    _context.Startup.Enable(_context.ExecutablePath);
                }
                else
                {
                    _context.Startup.Disable();
                }
            }
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"开机自启设置失败：{ex.Message}",
                "ScreenMate",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }

        try
        {
            _context.Store.Save(settings);
            _context.OnSaved(settings);
        }
        catch (Exception ex)
        {
            System.Windows.MessageBox.Show(
                this,
                $"设置保存失败：{ex.Message}\n\n请检查磁盘空间与文件夹权限后重试。日志目录：{_context.LogDirectory}",
                "ScreenMate",
                MessageBoxButton.OK,
                MessageBoxImage.Error);
            return;
        }

        CloseWindow();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        CloseWindow();
    }

    /// <summary>
    /// 关闭设置窗口。
    ///
    /// 注意：**不能**给 DialogResult 赋值——设置窗口是非模态打开的（<c>Show()</c>），
    /// WPF 只允许给 ShowDialog 打开的窗口设 DialogResult，否则抛 InvalidOperationException，
    /// 未处理异常会直接带崩整个进程（真机事故：点「保存」→ 界面卡住几秒 → 进程消失）。
    /// </summary>
    private void CloseWindow() => Close();

    // ---- 场景管理（docs/design/05-dashboard-scenes.md）----

    private void RefreshSceneList()
    {
        ScenesList.ItemsSource = null;
        ScenesList.ItemsSource = _context.Settings.Scenes;
        ScheduleSceneBox.ItemsSource = null;
        ScheduleSceneBox.ItemsSource = _context.Settings.Scenes;
    }

    private Scene? SelectedScene => ScenesList.SelectedItem as Scene;

    private void OnSceneSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedScene is { } scene)
        {
            SceneNameBox.Text = scene.Name;
        }
    }

    private void OnCreateScene(object sender, RoutedEventArgs e)
    {
        var name = SceneNameBox.Text.Trim();
        if (name.Length == 0)
        {
            System.Windows.MessageBox.Show(this, "请先在「名称」里填场景名。", "场景", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_context.Settings.Scenes.Any(s => string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            System.Windows.MessageBox.Show(this, $"已存在同名场景：{name}", "场景", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        // 「当前设置」= 窗口里此刻看到的这组值（含未保存的修改）。
        CaptureSettingsFromUi();
        var scene = Scene.CreateFrom(_context.Settings, name, EnabledPluginIdsInUiOrder());
        _context.Settings.Scenes.Add(scene);
        _context.Store.Save(_context.Settings);

        RefreshSceneList();
        ScenesList.SelectedItem = scene;
        SceneHint.Text = $"已创建场景「{name}」：{scene.PluginIds.Count} 个插件。";
    }

    private void OnUpdateScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            System.Windows.MessageBox.Show(this, "先在列表里选一个场景。", "场景", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        CaptureSettingsFromUi();
        scene.UpdateFrom(_context.Settings, EnabledPluginIdsInUiOrder());
        _context.Store.Save(_context.Settings);

        SceneHint.Text = $"场景「{scene.Name}」已更新为当前设置（{scene.PluginIds.Count} 个插件）。";
    }

    private void OnRenameScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            System.Windows.MessageBox.Show(this, "先在列表里选一个场景。", "场景", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var name = SceneNameBox.Text.Trim();
        if (name.Length == 0)
        {
            System.Windows.MessageBox.Show(this, "「名称」不能为空。", "场景", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (_context.Settings.Scenes.Any(s => !ReferenceEquals(s, scene) && string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            System.Windows.MessageBox.Show(this, $"已存在同名场景：{name}", "场景", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        scene.Name = name;
        _context.Store.Save(_context.Settings);
        RefreshSceneList();
        ScenesList.SelectedItem = scene;
        SceneHint.Text = $"场景已重命名为「{name}」。";
    }

    private void OnDeleteScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            System.Windows.MessageBox.Show(this, "先在列表里选一个场景。", "场景", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            this,
            $"确定删除场景「{scene.Name}」？（只是删预设，不影响已装插件和当前设置）",
            "删除场景",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _context.Settings.Scenes.Remove(scene);
        if (string.Equals(_context.Settings.ActiveSceneId, scene.Id, StringComparison.OrdinalIgnoreCase))
        {
            _context.Settings.ActiveSceneId = string.Empty;
        }

        _context.Store.Save(_context.Settings);
        RefreshSceneList();
        SceneHint.Text = $"已删除场景「{scene.Name}」。";
    }

    private void OnApplyScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            System.Windows.MessageBox.Show(this, "先在列表里选一个场景。", "场景", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        // 应用 = 场景快照写回设置 → 保存 → 通知组合根生效（壁纸重载 + 清单重写 + 仪表盘重载）。
        var installed = _context.PluginService.ListAll().Select(p => p.Id).ToList();
        scene.ApplyTo(_context.Settings, installed);
        _context.Store.Save(_context.Settings);
        _context.OnSaved(_context.Settings);

        Close();
    }

    // ---- 场景定时（docs/design/07-scene-schedule.md）----

    private static readonly DayOfWeek[] DayOrder =
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    };

    private CheckBox[] DayBoxes => new[] { DayBoxMon, DayBoxTue, DayBoxWed, DayBoxThu, DayBoxFri, DayBoxSat, DayBoxSun };

    private static string DayLabel(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };

    private void RefreshScheduleList()
    {
        SchedulesList.Items.Clear();
        foreach (var schedule in _context.Settings.SceneSchedules)
        {
            SchedulesList.Items.Add(new ListBoxItem
            {
                Content = DescribeSchedule(schedule),
                Tag = schedule,
            });
        }
    }

    private string DescribeSchedule(SceneSchedule schedule)
    {
        var scene = _context.Settings.Scenes.FirstOrDefault(s => s.Id == schedule.SceneId);
        var sceneName = scene?.Name ?? "（场景已删）";
        var days = schedule.Days.Count == 0 ? "每天" : string.Join(" ", schedule.Days.Select(DayLabel));
        var suffix = schedule.Enabled ? string.Empty : " 已停用";
        return $"{schedule.Time:hh\\:mm} → {sceneName}（{days}）{suffix}";
    }

    private void OnScheduleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SchedulesList.SelectedItem is not ListBoxItem { Tag: SceneSchedule schedule })
        {
            return;
        }

        ScheduleTimeBox.Text = schedule.Time.ToString("hh\\:mm");
        ScheduleSceneBox.SelectedValue = schedule.SceneId;
        ScheduleEnabledBox.IsChecked = schedule.Enabled;

        var boxes = DayBoxes;
        for (var i = 0; i < boxes.Length; i++)
        {
            boxes[i].IsChecked = schedule.Days.Contains(DayOrder[i]);
        }
    }

    private bool TryReadScheduleEditor(out TimeSpan time, out Scene scene, out List<DayOfWeek> days, out bool enabled)
    {
        time = default;
        scene = null!;
        days = new List<DayOfWeek>();
        enabled = ScheduleEnabledBox.IsChecked == true;

        if (!TimeSpan.TryParse(ScheduleTimeBox.Text.Trim(), out time) || time.TotalHours >= 24)
        {
            System.Windows.MessageBox.Show(this, "时间格式不对，请用 24 小时制，如 09:00。", "定时", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        if (ScheduleSceneBox.SelectedItem is not Scene picked)
        {
            System.Windows.MessageBox.Show(this, "先选一个目标场景（没有场景就先去「场景」页创建）。", "定时", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }

        scene = picked;
        var boxes = DayBoxes;
        for (var i = 0; i < boxes.Length; i++)
        {
            if (boxes[i].IsChecked == true)
            {
                days.Add(DayOrder[i]);
            }
        }

        return true;
    }

    private void OnAddSchedule(object sender, RoutedEventArgs e)
    {
        if (!TryReadScheduleEditor(out var time, out var scene, out var days, out var enabled))
        {
            return;
        }

        var schedule = new SceneSchedule
        {
            SceneId = scene.Id,
            Time = time,
            Days = days,
            Enabled = enabled,
        };
        _context.Settings.SceneSchedules.Add(schedule);
        _context.Store.Save(_context.Settings);

        RefreshScheduleList();
        SchedulesList.SelectedItem = SchedulesList.Items[^1];
        ScheduleHint.Text = $"已添加定时：{time:hh\\:mm} → {scene.Name}。";
    }

    private void OnUpdateSchedule(object sender, RoutedEventArgs e)
    {
        if (SchedulesList.SelectedItem is not ListBoxItem { Tag: SceneSchedule schedule })
        {
            System.Windows.MessageBox.Show(this, "先在列表里选一条规则。", "定时", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        if (!TryReadScheduleEditor(out var time, out var scene, out var days, out var enabled))
        {
            return;
        }

        schedule.SceneId = scene.Id;
        schedule.Time = time;
        schedule.Days = days;
        schedule.Enabled = enabled;
        _context.Store.Save(_context.Settings);

        RefreshScheduleList();
        ScheduleHint.Text = $"已更新定时：{time:hh\\:mm} → {scene.Name}。";
    }

    private void OnDeleteSchedule(object sender, RoutedEventArgs e)
    {
        if (SchedulesList.SelectedItem is not ListBoxItem { Tag: SceneSchedule schedule })
        {
            System.Windows.MessageBox.Show(this, "先在列表里选一条规则。", "定时", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        var answer = System.Windows.MessageBox.Show(
            this,
            "确定删除这条定时规则？",
            "删除定时",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question,
            MessageBoxResult.No);

        if (answer != MessageBoxResult.Yes)
        {
            return;
        }

        _context.Settings.SceneSchedules.Remove(schedule);
        _context.Store.Save(_context.Settings);
        RefreshScheduleList();
        ScheduleHint.Text = "已删除定时规则。";
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        var service = _context.Update;
        InstallUpdateButton.IsEnabled = false;
        ReleaseNotesText.Text = string.Empty;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        UpdateProgressBar.Value = 0;
        UpdateStatusText.Text = "正在检查更新…";

        UpdateResult result;
        try
        {
            result = await service.CheckAsync();
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"检查失败：{ex.Message}";
            return;
        }

        UpdateStatusText.Text = result.Message;
        if (result.Stage == UpdateStage.UpdateAvailable)
        {
            ReleaseNotesText.Text = string.IsNullOrWhiteSpace(result.ReleaseNotes)
                ? "（该版本没有更新说明）"
                : result.ReleaseNotes;
            InstallUpdateButton.IsEnabled = true;
        }
    }

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        var service = _context.Update;
        InstallUpdateButton.IsEnabled = false;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressBar.Value = 0;
        UpdateStatusText.Text = "正在下载更新包…";

        var progress = new Progress<int>(percent => UpdateProgressBar.Value = percent);
        UpdateResult result;
        try
        {
            result = await service.DownloadAsync(progress);
        }
        catch (Exception ex)
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = $"下载失败：{ex.Message}";
            return;
        }

        if (result.Stage != UpdateStage.ReadyToInstall)
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = result.Message;
            return;
        }

        UpdateStatusText.Text = "下载完成，正在重启安装…";
        try
        {
            service.ApplyAndRestart();
        }
        catch (Exception ex)
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = $"应用更新失败：{ex.Message}";
        }
    }

    private static JsonElement ToJson(Control control, PluginSetting setting)
    {
        switch (control)
        {
            case CheckBox checkBox:
                return JsonSerializer.SerializeToElement(checkBox.IsChecked == true);
            case ComboBox combo:
                return JsonSerializer.SerializeToElement(combo.SelectedItem?.ToString() ?? string.Empty);
            case TextBox textBox:
                var text = textBox.Text.Trim();
                if (setting.IsNumber && double.TryParse(text, out var number))
                {
                    return JsonSerializer.SerializeToElement(number);
                }

                return JsonSerializer.SerializeToElement(text);
            default:
                return JsonSerializer.SerializeToElement(string.Empty);
        }
    }

    private sealed class SecretControls
    {
        public required PluginSecret Secret { get; init; }

        public required PasswordBox PasswordBox { get; init; }

        public required TextBox PlainBox { get; init; }

        public required TextBlock Status { get; init; }
    }

    private sealed class PluginControls
    {
        public required PluginDescriptor Descriptor { get; init; }

        public required CheckBox Enabled { get; init; }

        public required GroupBox Group { get; init; }

        public required Button UpButton { get; init; }

        public required Button DownButton { get; init; }

        public Dictionary<string, (Control Control, PluginSetting Setting)> Fields { get; } = new();

        public Dictionary<string, SecretControls> Secrets { get; } = new();
    }
}
