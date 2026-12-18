using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using ScreenMate.Core.Places;
using ScreenMate.Plugins;

namespace ScreenMate.App.Settings;

/// <summary>
/// `places` 设置类型的编辑控件（规范见 docs/design/42 §2.2；组件登记在 docs/design/40 §七）。
///
/// <para>页面只做胶水：条目的解析 / 去重 / 上限 / 序列化都在 <see cref="PluginPlaceList" />（有单测）；
/// 候选搜索与解析在 <see cref="PlaceSearchService" /> / <see cref="PlaceSearchFormat" />（有单测）。</para>
/// </summary>
public sealed class PlaceListEditor : UserControl
{
    private static readonly TimeSpan SearchDebounce = TimeSpan.FromMilliseconds(350);

    private readonly PluginSetting _setting;
    private readonly Func<string, CancellationToken, Task<IReadOnlyList<PlaceCandidate>>> _search;
    private readonly Func<bool> _networkEnabled;
    private readonly List<PluginPlace> _places;

    private readonly StackPanel _rows = new();
    private readonly Button _addButton;
    private readonly Border _searchPanel;
    private readonly TextBox _searchBox = new();
    private readonly TextBlock _watermark;
    private readonly ListBox _candidates = new();
    private readonly TextBlock _searchHint;

    private DispatcherTimer? _debounce;
    private CancellationTokenSource? _searchCts;
    private int _searchSeq;

    public PlaceListEditor(
        PluginSetting setting,
        System.Text.Json.JsonElement value,
        Func<string, CancellationToken, Task<IReadOnlyList<PlaceCandidate>>> search,
        Func<bool> networkEnabled)
    {
        _setting = setting;
        _search = search;
        _networkEnabled = networkEnabled;
        _places = PluginPlaceList.Parse(value, setting.AllowAuto).ToList();

        var root = new StackPanel();
        root.SetResourceReference(MarginProperty, "SettingRowMarginThickness");

        var title = new TextBlock { Text = setting.Label };
        title.SetResourceReference(StyleProperty, "SettingTitleStyle");
        root.Children.Add(title);

        if (!string.IsNullOrWhiteSpace(setting.Description))
        {
            var description = new TextBlock { Text = setting.Description };
            description.SetResourceReference(StyleProperty, "SettingDescriptionStyle");
            root.Children.Add(description);
        }

        _rows.Margin = new Thickness(0, 4, 0, 0);
        root.Children.Add(_rows);

        // ---- 添加按钮 ----
        _addButton = new Button
        {
            Margin = new Thickness(0, 8, 0, 0),
            HorizontalAlignment = HorizontalAlignment.Left,
            Content = BuildButtonContent("\uE710", "添加地点"),
            ToolTip = $"最多添加 {PluginStandard.MaxPlaceItems} 个地点",
        };
        _addButton.Click += (_, _) => OpenSearchPanel();
        root.Children.Add(_addButton);

        // ---- 内联搜索面板 ----
        _watermark = new TextBlock
        {
            Text = "输入城市或区县名，如「成都」",
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
            Margin = new Thickness(12, 0, 0, 0),
        };
        _watermark.SetResourceReference(StyleProperty, "SettingDescriptionStyle");
        _watermark.SetResourceReference(ForegroundProperty, "TextTertiaryBrush");

        _searchBox.TextChanged += OnSearchTextChanged;
        _searchBox.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                CloseSearchPanel();
                e.Handled = true;
            }
        };

        var box = new Grid();
        box.Children.Add(_searchBox);
        box.Children.Add(_watermark);

        var cancel = new Button { Content = "取消", Margin = new Thickness(8, 0, 0, 0) };
        cancel.Click += (_, _) => CloseSearchPanel();

        var searchRow = new Grid();
        searchRow.ColumnDefinitions.Add(new ColumnDefinition());
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(box, 0);
        Grid.SetColumn(cancel, 1);
        searchRow.Children.Add(box);
        searchRow.Children.Add(cancel);

        _candidates.MaxHeight = 240;
        _candidates.Margin = new Thickness(0, 6, 0, 0);
        _candidates.Visibility = Visibility.Collapsed;
        _candidates.PreviewMouseLeftButtonUp += OnCandidateClicked;
        _candidates.KeyDown += OnCandidateKeyDown;

        _searchHint = new TextBlock { Visibility = Visibility.Collapsed };
        _searchHint.SetResourceReference(StyleProperty, "HintTextStyle");

        var searchStack = new StackPanel();
        searchStack.Children.Add(searchRow);
        searchStack.Children.Add(_candidates);
        searchStack.Children.Add(_searchHint);

        _searchPanel = new Border
        {
            Child = searchStack,
            Margin = new Thickness(0, 8, 0, 0),
            Padding = new Thickness(12),
            Visibility = Visibility.Collapsed,
            CornerRadius = (CornerRadius)FindResource("RadiusMediumCorner"),
            BorderThickness = new Thickness(1),
        };
        _searchPanel.SetResourceReference(BackgroundProperty, "SurfaceRaisedBrush");
        _searchPanel.SetResourceReference(BorderBrushProperty, "StrokeSubtleBrush");
        root.Children.Add(_searchPanel);

        Content = root;
        Unloaded += (_, _) => CloseSearchPanel();
        RebuildRows();
    }

    /// <summary>当前条目 → 设置 JSON（点「保存」时调用）。</summary>
    public System.Text.Json.JsonElement ToJson() => PluginPlaceList.ToJson(_places);

    /// <summary>当前条目（只读快照，测试 / 诊断用）。</summary>
    public IReadOnlyList<PluginPlace> Places => _places;

    // ---- 条目列表 ------------------------------------------------------------

    private void RebuildRows()
    {
        _rows.Children.Clear();

        if (_places.Count == 0)
        {
            var empty = new TextBlock { Text = "还没有地点，点下面的「添加地点」添加。" };
            empty.SetResourceReference(StyleProperty, "HintTextStyle");
            _rows.Children.Add(empty);
        }

        for (var i = 0; i < _places.Count; i++)
        {
            var place = _places[i];
            var index = i;
            _rows.Children.Add(BuildPlaceRow(place, index));
        }

        var full = _places.Count >= PluginStandard.MaxPlaceItems;
        _addButton.IsEnabled = !full;
        _addButton.ToolTip = full ? $"最多添加 {PluginStandard.MaxPlaceItems} 个地点" : "搜索并添加一个地点";
    }

    private UIElement BuildPlaceRow(PluginPlace place, int index)
    {
        var name = new TextBlock
        {
            Text = place.Auto ? "自动定位" : place.Name,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };
        name.SetResourceReference(StyleProperty, "SettingTitleStyle");

        var secondaryText = SecondaryText(place);
        var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        texts.Children.Add(name);
        if (secondaryText.Length > 0)
        {
            var secondary = new TextBlock { Text = secondaryText, TextTrimming = TextTrimming.CharacterEllipsis };
            secondary.SetResourceReference(StyleProperty, "SettingDescriptionStyle");
            texts.Children.Add(secondary);
        }

        var remove = new Button
        {
            Content = Glyph("\uE711"),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(12, 0, 0, 0),
            IsEnabled = _places.Count > 1,
            ToolTip = _places.Count > 1 ? "移除" : "至少保留一个地点",
        };
        AutomationProperties.SetName(remove, "移除" + place.Label);
        remove.Click += (_, _) => RemoveAt(index);

        var row = new Grid();
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(texts, 0);
        Grid.SetColumn(remove, 1);
        row.Children.Add(texts);
        row.Children.Add(remove);

        var border = new Border
        {
            Child = row,
            Padding = new Thickness(12, 6, 6, 6),
            Margin = new Thickness(0, 4, 0, 0),
            CornerRadius = (CornerRadius)FindResource("RadiusMediumCorner"),
            BorderThickness = new Thickness(1),
        };
        border.SetResourceReference(BackgroundProperty, "SurfaceRaisedBrush");
        border.SetResourceReference(BorderBrushProperty, "StrokeSubtleBrush");
        return border;
    }

    private static string SecondaryText(PluginPlace place)
    {
        if (place.Auto)
        {
            return "按当前网络位置";
        }

        if (!string.IsNullOrWhiteSpace(place.Region))
        {
            return place.Region!;
        }

        if (place.HasCoordinates)
        {
            return place.Lat!.Value.ToString("0.##", CultureInfo.InvariantCulture) + ", " +
                place.Lon!.Value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        return "按名称查找";
    }

    private void RemoveAt(int index)
    {
        if (index < 0 || index >= _places.Count || _places.Count <= 1)
        {
            return;
        }

        _places.RemoveAt(index);
        RebuildRows();
    }

    // ---- 搜索面板 ------------------------------------------------------------

    private void OpenSearchPanel()
    {
        if (_places.Count >= PluginStandard.MaxPlaceItems)
        {
            return;
        }

        _searchPanel.Visibility = Visibility.Visible;
        _searchBox.Text = string.Empty;
        _candidates.Items.Clear();
        _candidates.Visibility = Visibility.Collapsed;
        _searchHint.Visibility = Visibility.Collapsed;
        _searchBox.Focus();

        if (!_networkEnabled())
        {
            ShowHint("网络代理已关闭（在「常规」里开启后才能搜索地点）。");
            return;
        }

        // 允许自动定位且还没有这一项时，先把「自动定位」作为快捷选项摆在候选区。
        RebuildCandidates(Array.Empty<PlaceCandidate>());
        ShowHint("至少输入 2 个字开始搜索。");
    }

    private void CloseSearchPanel()
    {
        _searchPanel.Visibility = Visibility.Collapsed;
        _debounce?.Stop();
        _searchCts?.Cancel();
        _searchSeq++;
        _candidates.Items.Clear();
        _searchHint.Visibility = Visibility.Collapsed;
    }

    private void OnSearchTextChanged(object sender, TextChangedEventArgs e)
    {
        _watermark.Visibility = string.IsNullOrEmpty(_searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;

        _debounce ??= new DispatcherTimer { Interval = SearchDebounce };
        _debounce.Stop();
        _debounce.Tick -= OnDebounceTick;
        _debounce.Tick += OnDebounceTick;

        var query = _searchBox.Text.Trim();
        if (query.Length < 2)
        {
            _searchSeq++;
            _candidates.Items.Clear();
            RebuildCandidates(Array.Empty<PlaceCandidate>());
            ShowHint(query.Length == 0 ? "至少输入 2 个字开始搜索。" : "至少输入 2 个字。");
            return;
        }

        _debounce.Start();
    }

    private void OnDebounceTick(object? sender, EventArgs e)
    {
        _debounce?.Stop();
        _ = RunSearchAsync();
    }

    private async Task RunSearchAsync()
    {
        if (!_networkEnabled())
        {
            ShowHint("网络代理已关闭（在「常规」里开启后才能搜索地点）。");
            return;
        }

        var query = _searchBox.Text.Trim();
        if (query.Length < 2)
        {
            return;
        }

        _searchCts?.Cancel();
        _searchCts?.Dispose();
        _searchCts = new CancellationTokenSource();
        var cts = _searchCts;
        var seq = ++_searchSeq;

        ShowHint("搜索中…");
        try
        {
            var results = await _search(query, cts.Token);
            if (seq != _searchSeq || cts.IsCancellationRequested)
            {
                return;
            }

            RebuildCandidates(results);
            if (results.Count == 0)
            {
                ShowHint("没找到这个地方，换个关键词试试。");
            }
            else
            {
                HideHint();
            }
        }
        catch (OperationCanceledException)
        {
            // 新输入取消了旧请求：什么都不做。
        }
        catch (Exception ex)
        {
            if (seq != _searchSeq)
            {
                return;
            }

            _candidates.Items.Clear();
            RebuildCandidates(Array.Empty<PlaceCandidate>());
            ShowHint("搜索失败，请检查网络后重试。");
            _searchHint.ToolTip = ex.Message;
        }
    }

    private void RebuildCandidates(IReadOnlyList<PlaceCandidate> results)
    {
        _candidates.Items.Clear();

        if (_setting.AllowAuto && !PluginPlaceList.HasAuto(_places))
        {
            _candidates.Items.Add(BuildCandidateItem(new CandidateItem(PluginPlace.AutoPlace, "自动定位", "按当前网络位置")));
        }

        foreach (var candidate in results)
        {
            _candidates.Items.Add(BuildCandidateItem(new CandidateItem(null, candidate.Name, candidate.Region, candidate)));
            if (_candidates.Items.Count >= PlaceSearchFormat.MaxCandidates + 1)
            {
                break;
            }
        }

        _candidates.Visibility = _candidates.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private static ListBoxItem BuildCandidateItem(CandidateItem item)
    {
        var name = new TextBlock { Text = item.Name, TextTrimming = TextTrimming.CharacterEllipsis };
        name.SetResourceReference(StyleProperty, "SettingTitleStyle");

        var stack = new StackPanel();
        stack.Children.Add(name);
        if (!string.IsNullOrWhiteSpace(item.Region))
        {
            var region = new TextBlock { Text = item.Region, TextTrimming = TextTrimming.CharacterEllipsis };
            region.SetResourceReference(StyleProperty, "SettingDescriptionStyle");
            stack.Children.Add(region);
        }

        return new ListBoxItem { Content = stack, Tag = item };
    }

    private void OnCandidateClicked(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListBoxItem>(e.OriginalSource as DependencyObject) is { Tag: CandidateItem item })
        {
            Pick(item);
            e.Handled = true;
        }
    }

    private void OnCandidateKeyDown(object sender, KeyEventArgs e)
    {
        if ((e.Key is Key.Enter or Key.Space) && _candidates.SelectedItem is ListBoxItem { Tag: CandidateItem item })
        {
            Pick(item);
            e.Handled = true;
        }
    }

    private void Pick(CandidateItem item)
    {
        var place = item.IsAuto ? PluginPlace.AutoPlace : new PluginPlace(
            false,
            item.Candidate!.Name,
            string.IsNullOrWhiteSpace(item.Candidate.Region) ? null : item.Candidate.Region,
            item.Candidate.Lat,
            item.Candidate.Lon);

        if (!PluginPlaceList.TryAdd(_places, place, _setting.AllowAuto))
        {
            ShowHint(_places.Count >= PluginStandard.MaxPlaceItems
                ? $"最多添加 {PluginStandard.MaxPlaceItems} 个地点。"
                : "这个地点已经在列表里了。");
            return;
        }

        RebuildRows();
        CloseSearchPanel();
    }

    // ---- 小工具 --------------------------------------------------------------

    private void ShowHint(string text)
    {
        _searchHint.Text = text;
        _searchHint.ToolTip = null;
        _searchHint.Visibility = Visibility.Visible;
    }

    private void HideHint()
    {
        _searchHint.Visibility = Visibility.Collapsed;
    }

    private UIElement BuildButtonContent(string glyph, string label)
    {
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(Glyph(glyph));
        var text = new TextBlock { Text = label, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        stack.Children.Add(text);
        return stack;
    }

    private TextBlock Glyph(string code)
    {
        var glyph = new TextBlock { Text = code, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(TextBlock.FontFamilyProperty, "FontFamilyIcon");
        glyph.SetResourceReference(TextBlock.FontSizeProperty, "IconSizeValue");
        return glyph;
    }

    private static T? FindAncestor<T>(DependencyObject? node)
        where T : DependencyObject
    {
        while (node is not null)
        {
            if (node is T match)
            {
                return match;
            }

            node = System.Windows.Media.VisualTreeHelper.GetParent(node);
        }

        return null;
    }

    private sealed record CandidateItem(PluginPlace? AutoPlace, string Name, string Region, PlaceCandidate? Candidate = null)
    {
        public bool IsAuto => AutoPlace is not null;
    }
}
