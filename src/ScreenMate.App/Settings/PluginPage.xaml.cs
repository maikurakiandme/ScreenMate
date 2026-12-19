using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Places;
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
    private PlaceSearchService? _placeSearch;
    private CheckBox? _enabledBox;
    private TextBlock? _positionText;
    private SecretListEditor? _secretEditor;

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

        _secretEditor?.SavePendingValues();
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
        if (_state.Descriptor.Secrets.Count == 0)
        {
            return;
        }

        _secretEditor = new SecretListEditor(_context, _state.Descriptor);
        Root.Children.Add(_secretEditor);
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
}
