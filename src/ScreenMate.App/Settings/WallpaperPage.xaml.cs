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
    /// <summary>网络来源的下拉项（值取 <see cref="WallpaperNetworkSource" /> 同序）。</summary>
    private static readonly (WallpaperNetworkSource Source, string Label, string Hint)[] NetworkChoices =
    {
        (WallpaperNetworkSource.None, "不用（用本地壁纸）", "壁纸来自上面的本地图片 / 文件夹。"),
        (WallpaperNetworkSource.BingDaily, "必应每日图片", "微软每天精选的风景摄影（近 8 天轮播，含署名）。"),
        (WallpaperNetworkSource.PicsumRandom, "随机美图", "每天一批高质量摄影图（Unsplash 图库）。"),
        (WallpaperNetworkSource.NasaEpic, "地球每日照", "NASA 卫星每天拍的地球全景（深色星空底）。"),
    };

    public WallpaperPage(SettingsContext context)
    {
        InitializeComponent();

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

        var networkIndex = Array.FindIndex(NetworkChoices, c => c.Source == settings.WallpaperNetworkSource);
        NetworkSourceBox.SelectedIndex = networkIndex >= 0 ? networkIndex : 0;
        UpdateCustomIntervalVisibility();
        UpdateIntervalHint();
        UpdateWallpaperHint();
        UpdateNetworkHint();
    }

    public void Capture(AppSettings settings)
    {
        settings.WallpaperPath = WallpaperPathBox.Text.Trim();
        settings.WallpaperIntervalSeconds = CurrentIntervalSeconds();
        settings.WallpaperOrder = WallpaperOrderBox.SelectedIndex == 1 ? WallpaperOrder.Random : WallpaperOrder.Sequential;
        settings.WallpaperFit = WallpaperFitBox.SelectedIndex == 1 ? WallpaperFit.Contain : WallpaperFit.Cover;
        settings.WallpaperNetworkSource = NetworkSourceBox.SelectedIndex >= 0
            ? NetworkChoices[NetworkSourceBox.SelectedIndex].Source
            : WallpaperNetworkSource.None;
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
    }

    /// <summary>来源说明（行说明只说用途，技术细节不进设置页）。</summary>
    private void UpdateNetworkHint()
    {
        var index = NetworkSourceBox.SelectedIndex;
        NetworkHint.Text = index >= 0
            ? NetworkChoices[index].Hint
            : string.Empty;
    }
}
