using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Net;
using ScreenMate.Core.Places;
using ScreenMate.Core.Secrets;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
using ComboBoxItem = System.Windows.Controls.ComboBoxItem;
using Control = System.Windows.Controls.Control;
using TextBox = System.Windows.Controls.TextBox;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>
/// 单个插件的独立设置页：启用开关 + 插件自己的字段 + 密钥 + 位置尺寸说明。
///
/// 每个插件一页，页面顶部重复一次插件标识（图标 / 名称 / id / 版本 / 说明），
/// 避免在长表单里分不清自己在改哪个插件（见 docs/design/13-cursor-boundary-and-layout.md）。
/// </summary>
public partial class PluginPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;
    private readonly PluginEntryState _state;
    private readonly Dictionary<string, (Control Control, PluginSetting Setting)> _fields = new();
    private readonly Dictionary<string, SecretControls> _secrets = new();
    private PlaceSearchService? _placeSearch;
    private CheckBox? _enabledBox;
    private TextBlock? _positionText;

    public PluginPage(SettingsContext context, PluginEntryState state)
    {
        InitializeComponent();
        _context = context;
        _state = state;

        BuildHeader();
        BuildFields();
        BuildSecrets();
        BuildPositionHint();
    }

    public string Title => _state.Descriptor.Name;

    /// <inheritdoc />
    public string? Description => _state.Descriptor.Description;

    public void Load(AppSettings settings)
    {
        if (_enabledBox is not null)
        {
            _enabledBox.IsChecked = _state.Enabled;
        }

        RefreshPositionHint(settings);
    }

    public void Capture(AppSettings settings)
    {
        // 插件自己的字段与密钥在点「保存」时统一写（见 SavePluginValues）。
    }

    public void OnShown()
    {
        if (_enabledBox is not null)
        {
            _enabledBox.IsChecked = _state.Enabled;
        }
    }

    /// <summary>
    /// 外部改了启用状态（如副屏编辑模式里点了卡片叉号）→ 刷新本页的开关显示。
    /// </summary>
    public void RefreshEnabledState(bool enabled)
    {
        _state.Enabled = enabled;
        if (_enabledBox is not null)
        {
            _enabledBox.IsChecked = enabled;
        }
    }

    /// <summary>把插件字段与密钥写入插件设置存储（宿主代持密钥，见 docs/design/12）。</summary>
    public void SavePluginValues()
    {
        var values = new Dictionary<string, JsonElement>();
        foreach (var (key, (control, setting)) in _fields)
        {
            values[key] = ToJson(control, setting);
        }

        _context.PluginStore.Save(_state.Descriptor.Id, values);

        foreach (var (key, secret) in _secrets)
        {
            var value = secret.PasswordBox.Password;
            if (string.IsNullOrWhiteSpace(value))
            {
                // 留空 = 不改动已保存的密钥。
                continue;
            }

            _context.Secrets.Set(_state.Descriptor.Id, key, value);
            secret.PasswordBox.Password = string.Empty;
            secret.PlainBox.Text = string.Empty;
            RefreshSecretStatus(_state.Descriptor, secret.Secret, secret.Status);
        }
    }

    // ---- 头部（插件标识）---------------------------------------------------------

    private void BuildHeader()
    {
        // 页头是组件（徽标 + 名称 + 元信息），页面只留一行胶水 —— 不手拼 Grid（docs/design/40 §七）。
        Root.Children.Add(NewCard(PluginHeader.Create(_state.Descriptor)));

        // 启用开关单独一张卡：它是这个插件最重要的一项。
        _enabledBox = new CheckBox
        {
            IsChecked = _state.Enabled,
            Style = (Style)FindResource("ToggleSwitchStyle"),
        };
        _enabledBox.Checked += (_, _) => _state.Enabled = true;
        _enabledBox.Unchecked += (_, _) => _state.Enabled = false;

        Root.Children.Add(NewCard(new SettingRow
        {
            Header = "在副屏上显示这个插件",
            Description = "关掉后卡片不出现，它的设置与密钥都保留。",
            RowContent = _enabledBox,
        }));
    }

    // ---- 插件自己的字段 ---------------------------------------------------------

    private void BuildFields()
    {
        var plugin = _state.Descriptor;
        if (plugin.Schema.Count == 0)
        {
            return;
        }

        Root.Children.Add(NewSectionHeader("插件设置"));

        var stack = new StackPanel();
        foreach (var setting in plugin.Schema)
        {
            plugin.Settings.TryGetValue(setting.Key, out var value);
            stack.Children.Add(BuildField(setting, value));
        }

        Root.Children.Add(NewCard(stack));
    }

    private UIElement BuildField(PluginSetting setting, JsonElement value)
    {
        if (setting.IsPlaces)
        {
            // 地点列表编辑器占整行（标题 + 说明 + 条目 + 内联搜索），不套 SettingRow 的左右分栏。
            var editor = new PlaceListEditor(
                setting,
                value,
                SearchPlacesAsync,
                () => _context.Settings.NetProxyEnabled);
            _fields[setting.Key] = (editor, setting);
            return editor;
        }

        Control field;
        if (setting.IsBoolean)
        {
            field = new CheckBox
            {
                IsChecked = PluginSettingValue.ToBoolean(value),
                Style = (Style)FindResource("ToggleSwitchStyle"),
            };
        }
        else if (setting.IsSelect)
        {
            var combo = new ComboBox { Width = (double)FindResource("InputWidthValue") };
            foreach (var option in setting.Options)
            {
                // 显示名走 optionLabels（如「摄氏度（°C）」），Tag 里放真正存进设置的原始值。
                combo.Items.Add(new ComboBoxItem { Content = setting.OptionLabel(option), Tag = option });
            }

            var current = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
            combo.SelectedIndex = setting.Options.Count > 0
                ? Math.Min(PluginSettingValue.OptionIndex(setting, current), setting.Options.Count - 1)
                : -1;
            field = combo;
        }
        else
        {
            // 文本类设置（如地点列表）用标准输入宽度；数字用窄输入。
            field = new TextBox
            {
                Text = PluginSettingValue.ToDisplayText(setting, value),
                Width = (double)FindResource(setting.IsNumber ? "InputWidthNarrowValue" : "InputWidthValue"),
            };
        }

        _fields[setting.Key] = (field, setting);
        return new SettingRow { Header = setting.Label, Description = setting.Description, RowContent = field };
    }

    // ---- 密钥（宿主代持）-------------------------------------------------------

    private void BuildSecrets()
    {
        var plugin = _state.Descriptor;
        if (plugin.Secrets.Count == 0)
        {
            return;
        }

        Root.Children.Add(NewSectionHeader("密钥"));
        Root.Children.Add(new TextBlock
        {
            Text = "Key 由本机加密保存，插件本身拿不到明文（只拿得到查询结果）。",
            Style = (Style)FindResource("HintTextStyle"),
            Margin = new Thickness(0, 0, 0, 8),
        });

        // 密钥多的时候（如 token-usage 支持多家厂商）两张一行排布，避免一长串卡片把人看晕。
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        var rows = (plugin.Secrets.Count + 1) / 2;
        for (var r = 0; r < rows; r++)
        {
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }

        for (var i = 0; i < plugin.Secrets.Count; i++)
        {
            var card = BuildSecretField(plugin, plugin.Secrets[i]);
            var left = i % 2 == 0;
            card.Margin = new Thickness(0, 0, left ? 12 : 0, 0);
            card.VerticalAlignment = VerticalAlignment.Stretch;
            Grid.SetRow(card, i / 2);
            Grid.SetColumn(card, left ? 0 : 1);
            grid.Children.Add(card);
        }

        Root.Children.Add(grid);
    }

    private Border BuildSecretField(PluginDescriptor plugin, PluginSecret secret)
    {
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = secret.Label,
            Style = (Style)FindResource("SettingTitleStyle"),
            FontWeight = FontWeights.SemiBold,
        });

        var status = new TextBlock
        {
            Style = (Style)FindResource("HintTextStyle"),
            Margin = new Thickness(0, 2, 0, 0),
        };

        var passwordBox = new PasswordBox
        {
            Width = (double)FindResource("InputWidthValue"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        var plainBox = new TextBox
        {
            Width = (double)FindResource("InputWidthValue"),
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        var showBox = new CheckBox
        {
            Content = "显示",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
        };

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

        var inputRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        inputRow.Children.Add(passwordBox);
        inputRow.Children.Add(plainBox);
        inputRow.Children.Add(showBox);
        stack.Children.Add(inputRow);

        var buttonRow = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };

        foreach (var link in secret.ConsoleLinks)
        {
            var consoleButton = new Button { Content = link.Label, Margin = new Thickness(0, 0, 8, 6) };
            consoleButton.Click += (_, _) => OpenConsole(link, status);
            buttonRow.Children.Add(consoleButton);
        }

        var testButton = new Button { Content = "测试连接", Margin = new Thickness(0, 0, 8, 6) };
        testButton.Click += async (_, _) => await TestSecretAsync(plugin, secret, passwordBox.Password, status);
        buttonRow.Children.Add(testButton);

        var clearButton = new Button
        {
            Content = "清除",
            Margin = new Thickness(0, 0, 0, 6),
            Style = (Style)FindResource("DangerButtonStyle"),
        };
        clearButton.Click += (_, _) => ClearSecret(plugin, secret, passwordBox, plainBox, status);
        buttonRow.Children.Add(clearButton);

        stack.Children.Add(buttonRow);
        stack.Children.Add(status);

        RefreshSecretStatus(plugin, secret, status);

        _secrets[secret.Key] = new SecretControls
        {
            Secret = secret,
            PasswordBox = passwordBox,
            PlainBox = plainBox,
            Status = status,
        };

        return NewCard(stack);
    }

    private void RefreshSecretStatus(PluginDescriptor plugin, PluginSecret secret, TextBlock status)
    {
        var metadata = _context.Secrets.GetMetadata(plugin.Id, new[] { secret.Key });
        var meta = metadata.FirstOrDefault();
        status.Text = meta is { Configured: true }
            ? $"已配置（{meta.UpdatedAt?.ToLocalTime():yyyy-MM-dd HH:mm} 保存）。留空 = 不改动。"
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
                [secret.EffectiveAuthHeader] = secret.EffectiveAuthPrefix + value,
            };

            var proxy = new NetProxy();
            var response = await proxy.FetchAsync(new NetFetchRequest(secret.ProbeUrl!, "GET", headers, null, 15000));

            // 结论翻译在 Core（可单测）：HTTP 200 也可能是业务失败（厂商用错误码而非状态码）。
            status.Text = SecretProbe.Describe(response.Ok, response.Status, response.Error, response.Body);
        }
        catch (Exception ex)
        {
            status.Text = $"测试失败：{ex.Message}";
        }
    }

    // ---- 位置与尺寸 -------------------------------------------------------------

    private void BuildPositionHint()
    {
        var stack = new StackPanel();

        stack.Children.Add(new TextBlock
        {
            Text = "位置与尺寸",
            Style = (Style)FindResource("SettingTitleStyle"),
            FontWeight = FontWeights.SemiBold,
        });

        _positionText = new TextBlock
        {
            Style = (Style)FindResource("SettingDescriptionStyle"),
        };
        stack.Children.Add(_positionText);

        stack.Children.Add(new TextBlock
        {
            Text = "想调整位置？在「显示」页开启布局编辑，直接在副屏上拖动这张卡片。",
            Style = (Style)FindResource("HintTextStyle"),
        });

        Root.Children.Add(NewCard(stack));
    }

    // ---- 页面基元（卡片 / 分组标题）---------------------------------------------

    /// <summary>一张设置卡片（颜色 / 圆角 / 内边距全在 token 里）。</summary>
    private static Border NewCard(UIElement child)
    {
        var border = new Border
        {
            Child = child,
            Style = (Style)Application.Current.FindResource("SettingCardStyle"),
        };
        return border;
    }

    /// <summary>分组标题（官方指南：分组用 BodyStrong）。</summary>
    private static TextBlock NewSectionHeader(string text)
        => new()
        {
            Text = text,
            Style = (Style)Application.Current.FindResource("SectionHeaderStyle"),
        };

    private void RefreshPositionHint(AppSettings settings)
    {
        if (_positionText is null)
        {
            return;
        }

        var item = settings.Layout.FirstOrDefault(l =>
            string.Equals(l.PluginId, _state.Descriptor.Id, StringComparison.OrdinalIgnoreCase));

        _positionText.Text = item is null
            ? "当前使用网格默认位置（可在副屏上拖动后保存为自定义位置）。"
            : $"左 {item.X:P0} · 上 {item.Y:P0} · 宽 {item.W:P0} · 高 {item.H:P0}（相对副屏尺寸）";
    }

    private async Task<IReadOnlyList<PlaceCandidate>> SearchPlacesAsync(string query, CancellationToken cancellationToken)
    {
        _placeSearch ??= new PlaceSearchService();
        return await _placeSearch.SearchAsync(query, cancellationToken);
    }

    private static JsonElement ToJson(Control control, PluginSetting setting)
    {
        switch (control)
        {
            case PlaceListEditor places:
                return places.ToJson();
            case CheckBox checkBox:
                return PluginSettingValue.ToJson(setting, checkBox.IsChecked == true, null);
            case ComboBox combo:
                return PluginSettingValue.ToJson(setting, null, PluginSettingValue.OptionValueAt(setting, combo.SelectedIndex));
            case TextBox textBox:
                return PluginSettingValue.ToJson(setting, null, textBox.Text);
            default:
                return PluginSettingValue.ToJson(setting, null, string.Empty);
        }
    }

    private sealed class SecretControls
    {
        public required PluginSecret Secret { get; init; }

        public required PasswordBox PasswordBox { get; init; }

        public required TextBox PlainBox { get; init; }

        public required TextBlock Status { get; init; }
    }
}
