using System.IO;
using System.Windows;
using System.Windows.Controls;
using ScreenMate.Content;
using ScreenMate.Core.Settings;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>壁纸设置：单张图片 / 图片文件夹轮播 / 网络壁纸（视频 / 网页壁纸 2026-12-12 已删）。</summary>
public partial class WallpaperPage : UserControl, ISettingsPage
{
    /// <summary>网络来源的下拉项（只列现行来源；旧枚举值在 Load 里归一化到这些项）。</summary>
    private static readonly (WallpaperNetworkSource Source, string Label, string Hint)[] NetworkChoices =
    {
        (WallpaperNetworkSource.None, "不用（用本地壁纸）", "壁纸来自上面的本地图片 / 文件夹。"),
        (WallpaperNetworkSource.BingDaily, "必应每日一图", "每天一张精选风景人文摄影，国内直连，4K 画质，近 8 天轮播。"),
        (WallpaperNetworkSource.BirdPaperScenery, "风景大片（小鸟壁纸）", "国内图库的高清自然风光，4K 原图，每次刷新换一批。"),
        (WallpaperNetworkSource.BirdPaperFresh, "小清新（小鸟壁纸）", "国内图库的治愈系清新壁纸，4K 原图，每次刷新换一批。"),
        (WallpaperNetworkSource.BirdPaperAnimals, "萌宠动物（小鸟壁纸）", "国内图库的野生动物与萌宠，4K 原图，每次刷新换一批。"),
    };

    private readonly SettingsContext _context;
    private bool _statusSubscribed;

    public WallpaperPage(SettingsContext context)
    {
        _context = context;
        InitializeComponent();
        Loaded += (_, _) => SubscribeStatus();
        Unloaded += (_, _) => UnsubscribeStatus();
        SubscribeStatus();

        // 轮播间隔：常见预设 + 自定义（单位 秒 / 分钟 / 小时）；换算与范围校验在 Core 的 WallpaperInterval。
        foreach (var (label, _) in WallpaperInterval.Presets)
        {
            WallpaperIntervalBox.Items.Add(label);
        }

        WallpaperIntervalBox.Items.Add(WallpaperInterval.CustomLabel);
        IntervalUnitBox.Items.Add("秒");
        IntervalUnitBox.Items.Add("分钟");
        IntervalUnitBox.Items.Add("小时");
        IntervalUnitBox.SelectedIndex = 0;

        WallpaperOrderBox.Items.Add("顺序");
        WallpaperOrderBox.Items.Add("随机");

        WallpaperFitBox.Items.Add("填满（裁切）");
        WallpaperFitBox.Items.Add("完整（留边）");

        foreach (var choice in NetworkChoices)
        {
            NetworkSourceBox.Items.Add(choice.Label);
        }
    }

    public string Title => "壁纸";

    /// <inheritdoc />
    public string? Description => "副屏的底图：一张图片、一个轮播的文件夹，或自动更新的网络壁纸。";

    public void Load(AppSettings settings)
    {
        WallpaperPathBox.Text = settings.WallpaperPath;

        var seconds = settings.WallpaperIntervalSeconds;
        var presetIndex = -1;
        for (var i = 0; i < WallpaperInterval.Presets.Count; i++)
        {
            if (WallpaperInterval.Presets[i].Seconds == seconds)
            {
                presetIndex = i;
                break;
            }
        }

        if (presetIndex >= 0)
        {
            WallpaperIntervalBox.SelectedIndex = presetIndex;
        }
        else
        {
            // 自定义值：换算成「能整除的最大单位」填进输入框（90 秒 → 90 秒，5400 → 90 分钟）。
            var (value, unit) = WallpaperInterval.BestUnit(seconds);
            WallpaperIntervalBox.SelectedItem = WallpaperInterval.CustomLabel;
            IntervalValueBox.Text = value.ToString();
            IntervalUnitBox.SelectedIndex = unit switch
            {
                WallpaperIntervalUnit.Minutes => 1,
                WallpaperIntervalUnit.Hours => 2,
                _ => 0,
            };
        }

        WallpaperOrderBox.SelectedIndex = settings.WallpaperOrder == WallpaperOrder.Random ? 1 : 0;
        WallpaperFitBox.SelectedIndex = settings.WallpaperFit == WallpaperFit.Contain ? 1 : 0;

        var normalizedSource = NetworkWallpaperSources.NormalizeSource(settings.WallpaperNetworkSource);
        var networkIndex = Array.FindIndex(NetworkChoices, c => c.Source == normalizedSource);
        NetworkSourceBox.SelectedIndex = networkIndex >= 0 ? networkIndex : 0;
        UpdateCustomIntervalVisibility();
        UpdateIntervalHint();
        UpdateWallpaperHint();
        UpdateNetworkHint();
        UpdateNetworkStatus();
    }

    public void Capture(AppSettings settings)
    {
        settings.WallpaperPath = WallpaperPathBox.Text.Trim();
        settings.WallpaperIntervalSeconds = CurrentIntervalSeconds();
        settings.WallpaperOrder = WallpaperOrderBox.SelectedIndex == 1 ? WallpaperOrder.Random : WallpaperOrder.Sequential;
        settings.WallpaperFit = WallpaperFitBox.SelectedIndex == 1 ? WallpaperFit.Contain : WallpaperFit.Cover;
        settings.WallpaperNetworkSource = CurrentSelectedSource();
    }

    public void OnShown()
    {
    }

    private void OnPickWallpaperFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择壁纸图片",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|所有文件|*.*",
            CheckFileExists = true,
        };

        if (dialog.ShowDialog(Window.GetWindow(this)) == true)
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

    /// <summary>清除已选的壁纸（回到「还没设置壁纸」的初始状态）。</summary>
    private void OnClearWallpaper(object sender, RoutedEventArgs e)
    {
        WallpaperPathBox.Text = string.Empty;
        UpdateWallpaperHint();
    }

    /// <summary>当前输入的轮播间隔（秒；预设直接取，自定义走 WallpaperInterval 换算）。</summary>
    private int CurrentIntervalSeconds()
    {
        if (IsCustomInterval())
        {
            WallpaperInterval.FromCustom(IntervalValueBox.Text, CurrentUnit(), out var seconds, out _);
            return seconds;
        }

        var index = WallpaperIntervalBox.SelectedIndex;
        return index >= 0 && index < WallpaperInterval.Presets.Count
            ? WallpaperInterval.Presets[index].Seconds
            : 30;
    }

    private bool IsCustomInterval()
        => WallpaperIntervalBox.SelectedItem is string label && label == WallpaperInterval.CustomLabel;

    private WallpaperIntervalUnit CurrentUnit() => IntervalUnitBox.SelectedIndex switch
    {
        1 => WallpaperIntervalUnit.Minutes,
        2 => WallpaperIntervalUnit.Hours,
        _ => WallpaperIntervalUnit.Seconds,
    };

    private void OnIntervalSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateCustomIntervalVisibility();
        UpdateIntervalHint();
    }

    private void OnIntervalCustomChanged(object sender, RoutedEventArgs e)
    {
        UpdateIntervalHint();
    }

    private void UpdateCustomIntervalVisibility()
    {
        IntervalCustomRow.Visibility = IsCustomInterval() ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>自定义输入的校验提示（一行说完；没问题时不占地方）。</summary>
    private void UpdateIntervalHint()
    {
        if (!IsCustomInterval())
        {
            IntervalHint.Text = string.Empty;
            return;
        }

        WallpaperInterval.FromCustom(IntervalValueBox.Text, CurrentUnit(), out _, out var error);
        IntervalHint.Text = error ?? string.Empty;
    }

    private void UpdateWallpaperHint()
    {
        var path = WallpaperPathBox.Text.Trim();
        if (path.Length == 0)
        {
            WallpaperHint.Text = "还没设置壁纸。";
            return;
        }

        // 素材判定只有一份实现（WallpaperCatalog，Content 层），提示文案与实际轮播内容不会各说各话。
        var catalog = new WallpaperCatalog(new WallpaperOptions(
            path,
            CurrentIntervalSeconds(),
            WallpaperOrderBox.SelectedIndex == 1 ? WallpaperOrder.Random : WallpaperOrder.Sequential,
            WallpaperFitBox.SelectedIndex == 1 ? WallpaperFit.Contain : WallpaperFit.Cover));

        var summary = catalog.Summary();

        switch (summary.Kind)
        {
            case WallpaperKind.Image:
                WallpaperHint.Text = $"单图：{Path.GetFileName(path)}";
                return;

            case WallpaperKind.Folder:
                WallpaperHint.Text = summary.Images == 0
                    ? "文件夹里没有图片（支持 jpg / png / bmp / gif / webp / tif）。"
                    : $"文件夹轮播：{summary.Images} 张图片。";
                return;

            default:
                // 旧设置里的视频 / 网页壁纸也走这里（那两种已删）。
                WallpaperHint.Text = "没找到可用的壁纸：选一张图片，或一个装满图片的文件夹。";
                return;
        }
    }

    private void OnNetworkSourceChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateNetworkHint();
        UpdateNetworkStatus();
    }

    /// <summary>来源说明（行说明只说用途，技术细节不进设置页）。</summary>
    private void UpdateNetworkHint()
    {
        var index = NetworkSourceBox.SelectedIndex;
        NetworkHint.Text = index >= 0
            ? NetworkChoices[index].Hint
            : string.Empty;
    }

    private WallpaperNetworkSource CurrentSelectedSource()
        => NetworkSourceBox.SelectedIndex >= 0
            ? NetworkChoices[NetworkSourceBox.SelectedIndex].Source
            : WallpaperNetworkSource.None;

    private static string LabelFor(WallpaperNetworkSource source)
    {
        foreach (var choice in NetworkChoices)
        {
            if (choice.Source == source)
            {
                return choice.Label;
            }
        }

        return "网络壁纸";
    }

    private void SubscribeStatus()
    {
        if (_statusSubscribed || _context.NetworkWallpaper is null)
        {
            return;
        }

        _context.NetworkWallpaper.StatusChanged += OnNetworkWallpaperStatusChanged;
        _statusSubscribed = true;
        UpdateNetworkStatus();
    }

    private void UnsubscribeStatus()
    {
        if (!_statusSubscribed || _context.NetworkWallpaper is null)
        {
            return;
        }

        _context.NetworkWallpaper.StatusChanged -= OnNetworkWallpaperStatusChanged;
        _statusSubscribed = false;
    }

    private void OnNetworkWallpaperStatusChanged(NetworkWallpaperStatus status)
    {
        if (Dispatcher.CheckAccess())
        {
            UpdateNetworkStatus();
        }
        else
        {
            Dispatcher.BeginInvoke(new Action(UpdateNetworkStatus));
        }
    }

    /// <summary>来源 + 状态行（只说人话，不甩术语）。</summary>
    private void UpdateNetworkStatus()
    {
        var coordinator = _context.NetworkWallpaper;
        var selected = CurrentSelectedSource();
        RefreshNetworkButton.IsEnabled = coordinator is not null
            && selected != WallpaperNetworkSource.None
            && !coordinator.Status.Refreshing;

        if (coordinator is null)
        {
            NetworkStatusText.Text = string.Empty;
            return;
        }

        var status = coordinator.Status;
        if (status.Source == WallpaperNetworkSource.None && !status.Refreshing && status.LastAttemptLocal is null)
        {
            NetworkStatusText.Text = "选了网络来源并保存后会自动刷新；也可以之后点「立即刷新」。";
            return;
        }

        if (status.Refreshing)
        {
            NetworkStatusText.Text = $"正在刷新「{LabelFor(status.Source)}」…";
            return;
        }

        if (status.LastAttemptLocal is null)
        {
            NetworkStatusText.Text = "还没刷新过。";
            return;
        }

        if (status.LastSuccess)
        {
            NetworkStatusText.Text = $"上次刷新成功：{status.LastSuccessLocal:MM-dd HH:mm}，共 {status.Count} 张。";
            return;
        }

        var time = status.LastAttemptLocal.Value.ToString("MM-dd HH:mm");
        var suffix = status.ActiveDirectory is null ? string.Empty : "（继续用已有的壁纸）";
        NetworkStatusText.Text = $"上次刷新没成功（{time}）：{status.Error ?? "网络不通"}{suffix}";
    }

    private async void OnRefreshNetwork(object sender, RoutedEventArgs e)
    {
        var coordinator = _context.NetworkWallpaper;
        if (coordinator is null)
        {
            return;
        }

        var selected = CurrentSelectedSource();
        if (selected == WallpaperNetworkSource.None)
        {
            NetworkStatusText.Text = "先在「来源」里选一个网络来源。";
            return;
        }

        var saved = NetworkWallpaperSources.NormalizeSource(_context.Settings.WallpaperNetworkSource);
        if (selected != saved)
        {
            NetworkStatusText.Text = "先点「保存」应用这个来源，再刷新。";
            return;
        }

        RefreshNetworkButton.IsEnabled = false;
        try
        {
            await coordinator.RefreshNowAsync();
            UpdateNetworkStatus();
        }
        catch (Exception ex)
        {
            NetworkStatusText.Text = $"刷新失败：{ex.Message}";
        }
        finally
        {
            UpdateNetworkStatus();
        }
    }
}
