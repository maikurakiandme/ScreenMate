using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using ScreenMate.Core.Net;
using ScreenMate.Core.Secrets;
using ScreenMate.Plugins;

namespace ScreenMate.App.Settings;

/// <summary>
/// 插件设置页的「密钥」区（docs/design/40 §七「密钥列表」/ docs/design/42 §2.3）：
/// 只列在用的密钥（已配置 ∪ 本次从下拉框添加）—— 每根横条 = 名称 + 状态 + Key 输入 + 说明 +
/// 控制台链接 + 「测试连接」+ 「清除 / 移除」；其余收在「添加密钥」下拉框里。
///
/// <para>显隐 / 可选项规则在 <see cref="PluginSecretPanelState" />（纯逻辑有单测）；
/// 这里只做控件胶水（建 / 显隐横条、读写 PasswordBox、调密钥存储与探测）—— App 层无自动化测试。</para>
/// </summary>
public sealed class SecretListEditor : UserControl
{
    private readonly SettingsContext _context;
    private readonly PluginDescriptor _plugin;
    private readonly Dictionary<string, SecretControls> _secrets = new();
    private readonly PluginSecretPanelState _secretState;
    private readonly StackPanel? _secretRows;
    private readonly TextBlock? _secretsEmptyHint;
    private readonly SettingRow? _secretPickerRow;
    private readonly ComboBox? _secretPicker;
    private bool _updatingSecretPicker;

    public SecretListEditor(SettingsContext context, PluginDescriptor plugin)
    {
        _context = context;
        _plugin = plugin;
        _secretState = new PluginSecretPanelState(plugin.Secrets);

        var root = new StackPanel();
        root.Children.Add(new TextBlock
        {
            Text = "密钥",
            Style = (Style)FindResource("SectionHeaderStyle"),
        });

        var hint = new TextBlock
        {
            Text = "Key 只保存在本机并加密，插件拿不到明文。",
            Style = (Style)FindResource("HintTextStyle"),
        };
        hint.Margin = new Thickness(0, 0, 0, 8);
        root.Children.Add(hint);

        var card = new StackPanel();

        _secretRows = new StackPanel();
        card.Children.Add(_secretRows);

        _secretsEmptyHint = new TextBlock
        {
            Text = "还没有密钥。用下面的下拉框添加。",
            Style = (Style)FindResource("HintTextStyle"),
        };
        card.Children.Add(_secretsEmptyHint);

        // 每个密钥建一根横条（只建一次；之后只切 Visibility，不重建输入框——不然会丢掉已输入的内容）。
        foreach (var secret in plugin.Secrets)
        {
            _secretRows.Children.Add(BuildSecretRow(plugin, secret));
        }

        _secretPicker = new ComboBox
        {
            Width = (double)FindResource("InputWidthValue"),
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(_secretPicker, "添加密钥");
        _secretPicker.SelectionChanged += OnSecretPickerChanged;

        _secretPickerRow = new SettingRow
        {
            Header = "添加密钥",
            Description = "只显示用到的厂商；没列出来的可以在这里添加。",
            RowContent = _secretPicker,
        };
        card.Children.Add(_secretPickerRow);

        root.Children.Add(new Border
        {
            Child = card,
            Style = (Style)FindResource("SettingCardStyle"),
        });

        Content = root;

        RefreshSecretStatuses();
        RefreshSecretVisibility();
    }

    /// <summary>把输入框里新填的 Key 写入宿主密钥存储（留空 = 不改动已保存的）；刷新状态与下拉框。</summary>
    public void SavePendingValues()
    {
        foreach (var (key, secret) in _secrets)
        {
            var value = secret.PasswordBox.Password;
            if (string.IsNullOrWhiteSpace(value))
            {
                continue;
            }

            _context.Secrets.Set(_plugin.Id, key, value);
            secret.PasswordBox.Password = string.Empty;
            secret.PlainBox.Text = string.Empty;
        }

        // 保存后配置状态变了：刷新各横条状态与下拉框可选项。
        RefreshSecretStatuses();
        RefreshSecretVisibility();
    }

    private Border BuildSecretRow(PluginDescriptor plugin, PluginSecret secret)
    {
        var title = new TextBlock { Text = secret.Label };
        title.SetResourceReference(StyleProperty, "SettingTitleStyle");
        title.FontWeight = FontWeights.SemiBold;
        title.VerticalAlignment = VerticalAlignment.Center;

        var meta = new TextBlock();
        meta.SetResourceReference(StyleProperty, "SettingMetaStyle");
        meta.VerticalAlignment = VerticalAlignment.Center;

        var header = new WrapPanel { VerticalAlignment = VerticalAlignment.Center };
        header.Children.Add(title);
        header.Children.Add(meta);

        var inputWidth = (double)FindResource("InputWidthValue");
        var passwordBox = new PasswordBox
        {
            Width = inputWidth,
            VerticalAlignment = VerticalAlignment.Center,
        };
        var plainBox = new TextBox
        {
            Width = inputWidth,
            VerticalAlignment = VerticalAlignment.Center,
            Visibility = Visibility.Collapsed,
        };
        AutomationProperties.SetName(passwordBox, $"{secret.Label} 的 Key");
        AutomationProperties.SetName(plainBox, $"{secret.Label} 的 Key（明文）");

        var showBox = new CheckBox
        {
            Content = "显示",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        AutomationProperties.SetName(showBox, $"显示 {secret.Label}");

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

        var inputRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
        };
        inputRow.Children.Add(passwordBox);
        inputRow.Children.Add(plainBox);
        inputRow.Children.Add(showBox);

        var description = new TextBlock { Text = secret.Description ?? string.Empty };
        description.SetResourceReference(StyleProperty, "SettingDescriptionStyle");
        description.Margin = new Thickness(0, 2, 0, 0);
        if (string.IsNullOrWhiteSpace(secret.Description))
        {
            description.Visibility = Visibility.Collapsed;
        }

        // 操作反馈（测试结果 / 打开控制台 / 清除失败）：有内容才出现，不许常驻。
        var status = new TextBlock { Visibility = Visibility.Collapsed };
        status.SetResourceReference(StyleProperty, "HintTextStyle");
        status.Margin = new Thickness(0, 4, 0, 0);

        var actions = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };

        foreach (var link in secret.ConsoleLinks)
        {
            var consoleButton = new Button
            {
                Content = link.Label,
                Style = (Style)FindResource("LinkButtonStyle"),
                VerticalAlignment = VerticalAlignment.Center,
            };
            AutomationProperties.SetName(consoleButton, $"{link.Label}（{secret.Label}）");
            consoleButton.Click += (_, _) => OpenConsole(link, status);
            actions.Children.Add(consoleButton);
        }

        var testButton = new Button
        {
            Content = "测试连接",
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
        };
        AutomationProperties.SetName(testButton, $"测试连接 {secret.Label}");
        testButton.Click += async (_, _) => await TestSecretAsync(plugin, secret, passwordBox.Password, status);
        actions.Children.Add(testButton);

        var clearButton = new Button
        {
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(8, 0, 0, 0),
            Style = (Style)FindResource("DangerButtonStyle"),
        };
        clearButton.Click += (_, _) => ClearSecret(plugin, secret, passwordBox, plainBox, status);
        actions.Children.Add(clearButton);

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        Grid.SetRow(header, 0);
        Grid.SetColumn(header, 0);
        grid.Children.Add(header);

        Grid.SetRow(inputRow, 0);
        Grid.SetColumn(inputRow, 1);
        grid.Children.Add(inputRow);

        Grid.SetRow(description, 1);
        Grid.SetColumn(description, 0);
        grid.Children.Add(description);

        Grid.SetRow(actions, 1);
        Grid.SetColumn(actions, 1);
        grid.Children.Add(actions);

        Grid.SetRow(status, 2);
        Grid.SetColumn(status, 0);
        Grid.SetColumnSpan(status, 2);
        grid.Children.Add(status);

        var border = new Border
        {
            Child = grid,
            Padding = new Thickness(12, 8, 12, 8),
            Margin = new Thickness(0, 4, 0, 0),
            CornerRadius = (CornerRadius)FindResource("RadiusMediumCorner"),
            BorderThickness = new Thickness(1),
        };
        border.SetResourceReference(BackgroundProperty, "SurfaceRaisedBrush");
        border.SetResourceReference(BorderBrushProperty, "StrokeSubtleBrush");

        _secrets[secret.Key] = new SecretControls
        {
            Secret = secret,
            Root = border,
            PasswordBox = passwordBox,
            PlainBox = plainBox,
            Meta = meta,
            Status = status,
            ClearButton = clearButton,
        };

        return border;
    }

    /// <summary>从密钥存储重读配置状态，刷新各横条的状态文字与「清除 / 移除」按钮。</summary>
    private void RefreshSecretStatuses()
    {
        var plugin = _plugin;
        if (_secretState is null || plugin.Secrets.Count == 0)
        {
            return;
        }

        var metadata = _context.Secrets.GetMetadata(plugin.Id, plugin.Secrets.Select(s => s.Key));
        _secretState.SetConfigured(metadata.Where(m => m.Configured).Select(m => m.Key));

        foreach (var item in metadata)
        {
            if (!_secrets.TryGetValue(item.Key, out var controls))
            {
                continue;
            }

            controls.Meta.Text = item is { Configured: true }
                ? $"已配置 · {item.UpdatedAt?.ToLocalTime():MM-dd HH:mm}"
                : "未配置";
            controls.ClearButton.Content = item.Configured ? "清除" : "移除";
            AutomationProperties.SetName(
                controls.ClearButton,
                item.Configured ? $"清除 {controls.Secret.Label}" : $"移除 {controls.Secret.Label}");
        }
    }

    /// <summary>按状态切换横条显隐与「添加密钥」下拉框（选完后把焦点落到新横条的输入框）。</summary>
    private void RefreshSecretVisibility(string? focusKey = null)
    {
        if (_secretState is null || _secretRows is null)
        {
            return;
        }

        var visible = _secretState.Visible.Select(s => s.Key).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, controls) in _secrets)
        {
            controls.Root.Visibility = visible.Contains(key) ? Visibility.Visible : Visibility.Collapsed;
        }

        if (_secretsEmptyHint is not null)
        {
            _secretsEmptyHint.Visibility = visible.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        RefreshSecretPicker();

        if (focusKey is not null && _secrets.TryGetValue(focusKey, out var added))
        {
            added.PasswordBox.Focus();
        }
    }

    private void RefreshSecretPicker()
    {
        if (_secretPicker is null || _secretPickerRow is null || _secretState is null)
        {
            return;
        }

        var show = _secretState.ShowPicker;
        _secretPickerRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show)
        {
            return;
        }

        // 重建候选项会触发 SelectionChanged → 用标志位挡住，避免自己把自己当成一次「添加」。
        _updatingSecretPicker = true;
        try
        {
            _secretPicker.Items.Clear();
            _secretPicker.Items.Add(new ComboBoxItem
            {
                Content = "选择要添加的密钥…",
                IsEnabled = false,
                IsSelected = true,
            });

            foreach (var secret in _secretState.Available)
            {
                _secretPicker.Items.Add(new ComboBoxItem { Content = secret.Label, Tag = secret.Key });
            }

            _secretPicker.SelectedIndex = 0;
        }
        finally
        {
            _updatingSecretPicker = false;
        }
    }

    private void OnSecretPickerChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (_updatingSecretPicker || _secretState is null || _secretPicker is null)
        {
            return;
        }

        if (_secretPicker.SelectedItem is not ComboBoxItem { Tag: string key })
        {
            return;
        }

        if (!_secretState.Add(key))
        {
            RefreshSecretPicker();
            return;
        }

        RefreshSecretVisibility(focusKey: key);
    }

    private static void ShowSecretStatus(TextBlock status, string text)
    {
        status.Text = text;
        status.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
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
            ShowSecretStatus(status, "已在浏览器打开控制台。登录后复制 Key 粘贴到输入框，再点「保存」。");
        }
        catch (Exception ex)
        {
            ShowSecretStatus(status, $"打开控制台失败：{ex.Message}");
        }
    }

    private void ClearSecret(PluginDescriptor plugin, PluginSecret secret, PasswordBox passwordBox, TextBox plainBox, TextBlock status)
    {
        var configured = _secretState?.IsConfigured(secret.Key) == true;
        try
        {
            // 未配置的临时行只是没存过东西：不调存储层的删除（没得删），直接收起。
            if (configured)
            {
                _context.Secrets.Delete(plugin.Id, secret.Key);
            }

            passwordBox.Password = string.Empty;
            plainBox.Text = string.Empty;
            ShowSecretStatus(status, string.Empty);

            if (configured)
            {
                RefreshSecretStatuses();
            }

            _secretState?.Dismiss(secret.Key);
            RefreshSecretVisibility();
        }
        catch (Exception ex)
        {
            // 清除失败：保留该行并报错，不假装成功了。
            ShowSecretStatus(status, $"{(configured ? "清除" : "移除")}失败：{ex.Message}");
        }
    }

    /// <summary>测试连接：用该密钥请求 manifest 里的探测地址（宿主直接发，不经过插件）。</summary>
    private async Task TestSecretAsync(PluginDescriptor plugin, PluginSecret secret, string typed, TextBlock status)
    {
        if (!_context.Settings.NetProxyEnabled)
        {
            ShowSecretStatus(status, "网络代理已关闭（设置 → 常规里可开启），无法测试。");
            return;
        }

        if (string.IsNullOrWhiteSpace(secret.ProbeUrl))
        {
            ShowSecretStatus(status, "这个密钥没有配置测试地址。");
            return;
        }

        var value = typed;
        if (string.IsNullOrWhiteSpace(value))
        {
            if (!_context.Secrets.TryGet(plugin.Id, secret.Key, out value))
            {
                ShowSecretStatus(status, "还没填 Key，也没有已保存的密钥。");
                return;
            }
        }

        ShowSecretStatus(status, "测试中…");

        try
        {
            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [secret.EffectiveAuthHeader] = secret.EffectiveAuthPrefix + value,
            };

            var proxy = new NetProxy();
            var response = await proxy.FetchAsync(new NetFetchRequest(secret.ProbeUrl!, "GET", headers, null, 15000));

            // 结论翻译在 Core（可单测）：HTTP 200 也可能是业务失败（厂商用错误码而非状态码）。
            ShowSecretStatus(status, SecretProbe.Describe(response.Ok, response.Status, response.Error, response.Body));
        }
        catch (Exception ex)
        {
            ShowSecretStatus(status, $"测试失败：{ex.Message}");
        }
    }

    private sealed class SecretControls
    {
        public required PluginSecret Secret { get; init; }

        /// <summary>整根横条（显隐靠它）。</summary>
        public required Border Root { get; init; }

        public required PasswordBox PasswordBox { get; init; }

        public required TextBox PlainBox { get; init; }

        /// <summary>名称右侧的状态（已配置 · MM-dd HH:mm / 未配置）。</summary>
        public required TextBlock Meta { get; init; }

        public required TextBlock Status { get; init; }

        /// <summary>清除（已配置）/ 移除（未配置）按钮。</summary>
        public required Button ClearButton { get; init; }
    }
}
