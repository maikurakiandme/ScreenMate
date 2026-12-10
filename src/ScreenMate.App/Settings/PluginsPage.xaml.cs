using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;
using CheckBox = System.Windows.Controls.CheckBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>
/// 插件总览：一眼看清有哪些插件、分别是干什么的，然后点进各自的独立设置页。
/// 启用开关与显示顺序在这里改（插件自己的参数在它自己的页面里改）。
/// </summary>
public partial class PluginsPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;
    private readonly List<PluginEntryState> _states;
    private readonly Action<string> _navigateToPlugin;
    private readonly Action _reloadStates;

    public PluginsPage(
        SettingsContext context,
        List<PluginEntryState> states,
        Action<string> navigateToPlugin,
        Action reloadStates)
    {
        InitializeComponent();
        _context = context;
        _states = states;
        _navigateToPlugin = navigateToPlugin;
        _reloadStates = reloadStates;

        Rebuild();
    }

    public string Title => "插件";

    /// <inheritdoc />
    public string? Description => "每个插件一张卡片：启用与顺序在这里改，参数与密钥在它自己的设置页里。";

    public void Load(AppSettings settings)
    {
        Rebuild();
    }

    public void Capture(AppSettings settings)
    {
        settings.DisabledPlugins = _states
            .Where(s => !s.Enabled)
            .Select(s => s.Descriptor.Id)
            .ToList();

        settings.PluginOrder = _states.Select(s => s.Descriptor.Id).ToList();
    }

    public void OnShown()
    {
        Rebuild();
    }

    private void Rebuild()
    {
        PluginsPanel.Children.Clear();

        if (_states.Count == 0)
        {
            var empty = new TextBlock { Text = "没有找到插件。" };
            empty.SetResourceReference(TextBlock.ForegroundProperty, "TextSecondaryBrush");
            PluginsPanel.Children.Add(empty);
            PluginHint.Text = "点「导入插件（zip）…」装一个插件试试。";
        }
        else
        {
            for (var index = 0; index < _states.Count; index++)
            {
                PluginsPanel.Children.Add(BuildRow(_states[index], index));
            }

            PluginHint.Text = "「启用」决定插件是否出现在副屏；点「设置…」进入该插件的独立设置页（参数、密钥都在那里）。"
                + "上移/下移调整副屏上的顺序。需要 API Key 的插件在自己的页面里填写：Key 由本机 DPAPI 加密保存，插件拿不到明文。";
        }

        RebuildExamples();
    }

    /// <summary>示例插件区（随包附带的示例，可一键安装）。</summary>
    private void RebuildExamples()
    {
        ExamplesPanel.Children.Clear();

        var examples = _context.PluginService.ListExamples();
        if (examples.Count == 0)
        {
            ExamplesSection.Visibility = Visibility.Collapsed;
            return;
        }

        ExamplesSection.Visibility = Visibility.Visible;

        foreach (var example in examples)
        {
            ExamplesPanel.Children.Add(BuildExampleRow(example));
        }
    }

    private UIElement BuildExampleRow(PluginExampleInfo example)
    {
        var border = new Border { Style = (Style)FindResource("SettingCardStyle") };

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var info = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock();
        title.Inlines.Add(new Run { Text = $"{example.Icon ?? "🧩"}  {example.Name}" });
        var version = new Run { Text = $"   v{example.Version}", FontSize = 11 };
        version.SetResourceReference(TextElement.ForegroundProperty, "TextTertiaryBrush");
        title.Inlines.Add(version);
        info.Children.Add(title);

        if (!string.IsNullOrWhiteSpace(example.Description))
        {
            var description = new TextBlock
            {
                Text = example.Description,
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)FindResource("SettingDescriptionStyle"),
            };
            info.Children.Add(description);
        }

        Grid.SetColumn(info, 0);
        row.Children.Add(info);

        var button = new Button
        {
            Content = example.Installed ? "已安装" : "安装",
            Margin = new Thickness(12, 0, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
            IsEnabled = !example.Installed,
        };

        if (!example.Installed)
        {
            button.Click += (_, _) => InstallExample(example);
        }

        Grid.SetColumn(button, 1);
        row.Children.Add(button);

        border.Child = row;
        return border;
    }

    private void InstallExample(PluginExampleInfo example)
    {
        var result = _context.PluginService.InstallExample(example.Id);
        if (!result.Success)
        {
            Dialogs.Warn(this, result.Message, "安装示例插件失败");
            return;
        }

        _reloadStates();
    }

    private UIElement BuildRow(PluginEntryState state, int index)
    {
        var plugin = state.Descriptor;

        var border = new Border { Style = (Style)FindResource("SettingCardStyle") };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var badge = new Border
        {
            Width = 34,
            Height = 34,
            CornerRadius = new CornerRadius(8),
            VerticalAlignment = VerticalAlignment.Center,
            Child = new TextBlock
            {
                Text = plugin.Badge,
                FontSize = 17,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        badge.SetResourceReference(Border.BackgroundProperty, "SubtleSelectedBrush");
        Grid.SetColumn(badge, 0);
        grid.Children.Add(badge);

        var info = new StackPanel { Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(info, 1);

        var title = new StackPanel { Orientation = Orientation.Horizontal };
        title.Children.Add(new TextBlock
        {
            Text = plugin.Name,
            FontWeight = FontWeights.SemiBold,
            VerticalAlignment = VerticalAlignment.Center,
        });

        var meta = new TextBlock
        {
            Text = $"{plugin.Id} · v{plugin.Version}{(plugin.IsBuiltIn ? " · 内置" : string.Empty)}",
            FontSize = 11,
            Margin = new Thickness(8, 1, 0, 0),
            VerticalAlignment = VerticalAlignment.Center,
        };
        meta.SetResourceReference(TextBlock.ForegroundProperty, "TextTertiaryBrush");
        title.Children.Add(meta);
        info.Children.Add(title);

        if (!string.IsNullOrWhiteSpace(plugin.Description))
        {
            info.Children.Add(new TextBlock
            {
                Text = plugin.Description,
                TextWrapping = TextWrapping.Wrap,
                Style = (Style)FindResource("SettingDescriptionStyle"),
            });
        }

        grid.Children.Add(info);

        var actions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(actions, 2);

        var enabled = new CheckBox
        {
            Content = "启用",
            IsChecked = state.Enabled,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 12, 0),
            Style = (Style)FindResource("ToggleSwitchStyle"),
        };
        enabled.Checked += (_, _) => state.Enabled = true;
        enabled.Unchecked += (_, _) => state.Enabled = false;
        actions.Children.Add(enabled);

        var settingsButton = new Button { Content = "设置…", Margin = new Thickness(0, 0, 6, 0) };
        settingsButton.Click += (_, _) => _navigateToPlugin(plugin.Id);
        actions.Children.Add(settingsButton);

        var upButton = new Button { Content = "上移", Margin = new Thickness(0, 0, 6, 0) };
        upButton.Click += (_, _) => Move(index, -1);
        actions.Children.Add(upButton);

        var downButton = new Button { Content = "下移", Margin = new Thickness(0, 0, 6, 0) };
        downButton.Click += (_, _) => Move(index, 1);
        actions.Children.Add(downButton);

        var uninstallButton = new Button
        {
            Content = "卸载",
            Style = (Style)FindResource("DangerButtonStyle"),
        };
        uninstallButton.Click += (_, _) => Uninstall(plugin);
        if (plugin.IsBuiltIn)
        {
            uninstallButton.IsEnabled = false;
            uninstallButton.ToolTip = "内置插件随包发布，不能卸载。";
        }
        else
        {
            uninstallButton.ToolTip = "删除插件目录与它的设置。";
        }

        actions.Children.Add(uninstallButton);

        grid.Children.Add(actions);
        border.Child = grid;
        return border;
    }

    /// <summary>上移/下移：交换相邻插件的位置（保留各插件已填好的设置）。</summary>
    private void Move(int index, int delta)
    {
        var target = index + delta;
        if (target < 0 || target >= _states.Count)
        {
            return;
        }

        (_states[index], _states[target]) = (_states[target], _states[index]);
        Rebuild();
    }

    private void OnOpenTemplateFolder(object sender, RoutedEventArgs e)
    {
        var path = _context.PluginTemplatePath;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
        {
            Dialogs.Info(this, $"找不到插件模板目录：{path}", "ScreenMate");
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
            Dialogs.Warn(this, $"打开模板目录失败：{ex.Message}\n\n路径：{path}", "ScreenMate");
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

        if (dialog.ShowDialog(Window.GetWindow(this)) != true)
        {
            return;
        }

        var result = _context.PluginService.ImportZip(dialog.FileName);
        if (!result.Success)
        {
            Dialogs.Warn(this, result.Message, "导入插件失败");
            return;
        }

        _reloadStates();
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
            Dialogs.Warn(this, result.Message, "导入插件失败");
            return;
        }

        _reloadStates();
    }

    private void Uninstall(PluginDescriptor plugin)
    {
        if (plugin.IsBuiltIn)
        {
            Dialogs.Info(this, "内置插件随包发布，不能卸载。", "ScreenMate");
            return;
        }

        var answer = Dialogs.Confirm(this, $"确定卸载插件「{plugin.Name}」（{plugin.Id}）？\n\n插件目录与它的设置会被删除，此操作不可撤销。", "卸载插件");

        if (!answer)
        {
            return;
        }

        if (!_context.PluginService.Uninstall(plugin.Id, out var message))
        {
            Dialogs.Warn(this, message, "卸载失败");
            return;
        }

        _reloadStates();
    }
}
