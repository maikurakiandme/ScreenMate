using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ScreenMate.Core.Net;
using ScreenMate.Core.Settings;
using ScreenMate.Plugins;
using CheckBox = System.Windows.Controls.CheckBox;
using ComboBox = System.Windows.Controls.ComboBox;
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
        var plugin = _state.Descriptor;

        var header = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(56) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var badge = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(10),
            Background = new SolidColorBrush(Color.FromArgb(40, 120, 200, 255)),
            Child = new TextBlock
            {
                Text = plugin.Badge,
                FontSize = 22,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
            },
        };
        Grid.SetColumn(badge, 0);
        header.Children.Add(badge);

        var info = new StackPanel { Margin = new Thickness(10, 0, 0, 0) };
        Grid.SetColumn(info, 1);
        info.Children.Add(new TextBlock
        {
            Text = plugin.Name,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
        });
        info.Children.Add(new TextBlock
        {
            Text = $"{plugin.Id} · v{plugin.Version}{(plugin.IsBuiltIn ? " · 内置" : " · 用户安装")}",
            Foreground = Brushes.Gray,
            FontSize = 12,
            Margin = new Thickness(0, 2, 0, 0),
        });

        if (!string.IsNullOrWhiteSpace(plugin.Description))
        {
            info.Children.Add(new TextBlock
            {
                Text = plugin.Description,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 6, 0, 0),
            });
        }

        header.Children.Add(info);
        Root.Children.Add(header);

        _enabledBox = new CheckBox
        {
            Content = "在副屏上显示这个插件",
            IsChecked = _state.Enabled,
            Margin = new Thickness(0, 0, 0, 10),
        };
        _enabledBox.Checked += (_, _) => _state.Enabled = true;
        _enabledBox.Unchecked += (_, _) => _state.Enabled = false;
        Root.Children.Add(_enabledBox);
    }

    // ---- 插件自己的字段 ---------------------------------------------------------

    private void BuildFields()
    {
        var plugin = _state.Descriptor;
        if (plugin.Schema.Count == 0)
        {
            return;
        }

        Root.Children.Add(new TextBlock
        {
            Text = "插件设置",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 4, 0, 6),
        });

        foreach (var setting in plugin.Schema)
        {
            plugin.Settings.TryGetValue(setting.Key, out var value);
            Root.Children.Add(BuildField(setting, value));
        }
    }

    private UIElement BuildField(PluginSetting setting, JsonElement value)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
        stack.Children.Add(new TextBlock { Text = setting.Label });

        Control field;
        if (setting.IsBoolean)
        {
            field = new CheckBox { IsChecked = value.ValueKind == JsonValueKind.True };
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
            field = new TextBox
            {
                Text = value.ValueKind == JsonValueKind.Number ? value.GetDouble().ToString("0.##") : string.Empty,
            };
        }
        else
        {
            field = new TextBox { Text = value.ValueKind == JsonValueKind.String ? value.GetString() ?? string.Empty : string.Empty };
        }

        stack.Children.Add(field);
        _fields[setting.Key] = (field, setting);
        return stack;
    }

    // ---- 密钥（宿主代持）-------------------------------------------------------

    private void BuildSecrets()
    {
        var plugin = _state.Descriptor;
        if (plugin.Secrets.Count == 0)
        {
            return;
        }

        Root.Children.Add(new TextBlock
        {
            Text = "密钥",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 14, 0, 4),
        });
        Root.Children.Add(new TextBlock
        {
            Text = "Key 由本机 DPAPI 加密保存，插件本身拿不到明文（只拿得到查询结果）。",
            Foreground = Brushes.Gray,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 4),
        });

        foreach (var secret in plugin.Secrets)
        {
            Root.Children.Add(BuildSecretField(plugin, secret));
        }
    }

    private UIElement BuildSecretField(PluginDescriptor plugin, PluginSecret secret)
    {
        var stack = new StackPanel { Margin = new Thickness(0, 12, 0, 0) };
        stack.Children.Add(new TextBlock { Text = secret.Label, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });

        var status = new TextBlock
        {
            Foreground = Brushes.Gray,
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

        _secrets[secret.Key] = new SecretControls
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
                // 业务错误：厂商返回 HTTP 200 + 业务错误码，不看响应体就会把假 Key 判成「测试通过」。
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

    /// <summary>
    /// 从响应体里找业务层错误（HTTP 200 但其实失败）。
    /// MiniMax：{"base_resp":{"status_code":1004,...}}；MiMo：{"error":{"message":"..."}}。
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

            if (root.TryGetProperty("success", out var success) && success.ValueKind == System.Text.Json.JsonValueKind.False)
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

    // ---- 位置与尺寸 -------------------------------------------------------------

    private void BuildPositionHint()
    {
        Root.Children.Add(new TextBlock
        {
            Text = "位置与尺寸",
            FontSize = 14,
            FontWeight = FontWeights.SemiBold,
            Margin = new Thickness(0, 14, 0, 4),
        });

        _positionText = new TextBlock
        {
            Foreground = Brushes.Gray,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
        };
        Root.Children.Add(_positionText);

        Root.Children.Add(new TextBlock
        {
            Text = "想调整位置？在「显示与布局」里开启布局编辑，直接在副屏上拖动这张卡片。",
            Foreground = Brushes.Gray,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        });
    }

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
}
