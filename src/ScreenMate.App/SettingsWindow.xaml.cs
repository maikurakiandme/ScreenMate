using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Startup;
using ScreenMate.Plugins;
using CheckBox = System.Windows.Controls.CheckBox;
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

    public required IReadOnlyList<PluginDescriptor> Plugins { get; init; }

    public required PluginSettingsStore PluginStore { get; init; }

    public required Core.Startup.StartupService Startup { get; init; }

    public required string ExecutablePath { get; init; }

    /// <summary>设置保存后由组合根执行（热键重注册、壁纸重载、仪表盘重载）。</summary>
    public required Action<AppSettings> OnSaved { get; init; }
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

        LoadSettings();
        BuildPluginPanel();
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
    }

    private void BuildPluginPanel()
    {
        var disabled = new HashSet<string>(_context.Settings.DisabledPlugins, StringComparer.OrdinalIgnoreCase);

        if (_context.Plugins.Count == 0)
        {
            PluginsPanel.Children.Add(new TextBlock
            {
                Text = "没有找到插件。",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
            return;
        }

        foreach (var plugin in _context.Plugins)
        {
            var group = new GroupBox { Header = $"{plugin.Name}（{plugin.Id}）v{plugin.Version}", Margin = new Thickness(0, 0, 0, 10) };
            var panel = new StackPanel { Margin = new Thickness(10, 6, 10, 10) };

            var enabled = new CheckBox { Content = "启用", IsChecked = !disabled.Contains(plugin.Id), Margin = new Thickness(0, 0, 0, 4) };
            panel.Children.Add(enabled);

            var controls = new PluginControls { Descriptor = plugin, Enabled = enabled };

            foreach (var setting in plugin.Schema)
            {
                plugin.Settings.TryGetValue(setting.Key, out var value);
                panel.Children.Add(BuildField(setting, value, controls));
            }

            group.Content = panel;
            PluginsPanel.Children.Add(group);
            _pluginControls.Add(controls);
        }

        PluginHint.Text = "取消勾选「启用」即可停用插件；设置改动保存后立即重载副屏内容。";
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
            Title = "选择壁纸图片或视频",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|视频文件|*.mp4;*.webm;*.m4v|所有文件|*.*",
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

        if (File.Exists(path))
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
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
            WallpaperHint.Text = $"文件夹轮播：{images} 张图片、{videos} 个视频。";
            return;
        }

        WallpaperHint.Text = "路径不存在。";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var settings = _context.Settings;

        settings.DashboardColumns = ColumnsBox.SelectedItem is int columns ? columns : 4;
        settings.GestureModifier = string.IsNullOrWhiteSpace(GestureBox.Text) ? "Alt" : GestureBox.Text.Trim();
        settings.EmergencyHotkey = string.IsNullOrWhiteSpace(HotkeyBox.Text) ? "Ctrl+Alt+M" : HotkeyBox.Text.Trim();
        settings.WallpaperPath = WallpaperPathBox.Text.Trim();
        settings.WallpaperIntervalSeconds = WallpaperIntervalBox.SelectedItem is int interval ? interval : 30;
        settings.WallpaperOrder = WallpaperOrderBox.SelectedIndex == 1 ? WallpaperOrder.Random : WallpaperOrder.Sequential;
        settings.WallpaperFit = WallpaperFitBox.SelectedIndex == 1 ? WallpaperFit.Contain : WallpaperFit.Cover;

        // 插件：启用状态 + 设置值
        var disabled = new List<string>();
        foreach (var plugin in _pluginControls)
        {
            if (plugin.Enabled.IsChecked != true)
            {
                disabled.Add(plugin.Descriptor.Id);
            }

            var values = new Dictionary<string, JsonElement>();
            foreach (var (key, (control, setting)) in plugin.Fields)
            {
                values[key] = ToJson(control, setting);
            }

            _context.PluginStore.Save(plugin.Descriptor.Id, values);
        }

        settings.DisabledPlugins = disabled;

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

        _context.Store.Save(settings);
        _context.OnSaved(settings);

        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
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

    private sealed class PluginControls
    {
        public required PluginDescriptor Descriptor { get; init; }

        public required CheckBox Enabled { get; init; }

        public Dictionary<string, (Control Control, PluginSetting Setting)> Fields { get; } = new();
    }
}
