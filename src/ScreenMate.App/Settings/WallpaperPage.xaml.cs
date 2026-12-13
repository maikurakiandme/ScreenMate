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

        WallpaperIntervalBox.Items.Add(10);
        WallpaperIntervalBox.Items.Add(30);
        WallpaperIntervalBox.Items.Add(60);
        WallpaperIntervalBox.Items.Add(300);
        WallpaperIntervalBox.Items.Add(600);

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
        if (!WallpaperIntervalBox.Items.Contains(settings.WallpaperIntervalSeconds))
        {
            WallpaperIntervalBox.Items.Add(settings.WallpaperIntervalSeconds);
        }

        WallpaperIntervalBox.SelectedItem = settings.WallpaperIntervalSeconds;
        WallpaperOrderBox.SelectedIndex = settings.WallpaperOrder == WallpaperOrder.Random ? 1 : 0;
        WallpaperFitBox.SelectedIndex = settings.WallpaperFit == WallpaperFit.Contain ? 1 : 0;

        var networkIndex = Array.FindIndex(NetworkChoices, c => c.Source == settings.WallpaperNetworkSource);
        NetworkSourceBox.SelectedIndex = networkIndex >= 0 ? networkIndex : 0;
        UpdateWallpaperHint();
        UpdateNetworkHint();
    }

    public void Capture(AppSettings settings)
    {
        settings.WallpaperPath = WallpaperPathBox.Text.Trim();
        settings.WallpaperIntervalSeconds = WallpaperIntervalBox.SelectedItem is int interval ? interval : 30;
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
            WallpaperIntervalBox.SelectedItem is int interval ? interval : 30,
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
