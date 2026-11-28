using System.IO;
using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>壁纸设置：图片 / 视频 / 网页壁纸，文件夹轮播与填充方式。</summary>
public partial class WallpaperPage : UserControl, ISettingsPage
{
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
    }

    public string Title => "壁纸";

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
        UpdateWallpaperHint();
    }

    public void Capture(AppSettings settings)
    {
        settings.WallpaperPath = WallpaperPathBox.Text.Trim();
        settings.WallpaperIntervalSeconds = WallpaperIntervalBox.SelectedItem is int interval ? interval : 30;
        settings.WallpaperOrder = WallpaperOrderBox.SelectedIndex == 1 ? WallpaperOrder.Random : WallpaperOrder.Sequential;
        settings.WallpaperFit = WallpaperFitBox.SelectedIndex == 1 ? WallpaperFit.Contain : WallpaperFit.Cover;
    }

    public void OnShown()
    {
    }

    private void OnPickWallpaperFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "选择壁纸图片、视频或网页",
            Filter = "图片文件|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp;*.tif;*.tiff|网页文件|*.html;*.htm|视频文件|*.mp4;*.webm;*.m4v|所有文件|*.*",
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
            WallpaperHint.Text = "未设置壁纸（副屏只显示插件）。";
            return;
        }

        // 网页壁纸：http(s):// 开头，多个地址用空格分隔（按轮播间隔切换）。
        if (path.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || path.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var count = path.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Length;
            WallpaperHint.Text = $"网页壁纸：{count} 个地址" + (count > 1 ? "（按轮播间隔切换）" : string.Empty)
                + "。注意：禁止嵌入的站点会显示空白；http 页面可能被浏览器按混合内容拦截。";
            return;
        }

        if (File.Exists(path))
        {
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is ".html" or ".htm")
            {
                WallpaperHint.Text = $"本地网页：{Path.GetFileName(path)}";
                return;
            }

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
            var pages = Directory
                .EnumerateFiles(path, "*", SearchOption.TopDirectoryOnly)
                .Count(f => f.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
                    || f.EndsWith(".htm", StringComparison.OrdinalIgnoreCase));
            WallpaperHint.Text = $"文件夹轮播：{images} 张图片、{videos} 个视频、{pages} 个网页。";
            return;
        }

        WallpaperHint.Text = "路径不存在。";
    }
}
