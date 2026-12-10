using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using ScreenMate.Core.Update;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>关于：版本、更新源、检查更新。</summary>
public partial class AboutPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;

    /// <summary>检查 / 下载共用的取消句柄（不为 null = 有一次更新操作在跑）。</summary>
    private CancellationTokenSource? _updateCts;

    public AboutPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        VersionText.Text = _context.Update.CurrentVersion;
        UpdateSourceText.Text = _context.Update.SourceDescription;
        UpdateStatusText.Text = _context.Update.CanCheckForUpdates
            ? "点击「检查更新」查询最新版本。"
            : "当前不是安装版（例如从目录直接运行），无法检查更新。";
    }

    public string Title => "关于";

    /// <inheritdoc />
    public string? Description => "当前版本、更新源与更新说明。";

    public void Load(AppSettings settings)
    {
    }

    public void Capture(AppSettings settings)
    {
    }

    public void OnShown()
    {
    }

    private async void OnCheckUpdate(object sender, RoutedEventArgs e)
    {
        if (_updateCts is not null)
        {
            return;
        }

        var service = _context.Update;
        InstallUpdateButton.IsEnabled = false;
        CheckUpdateButton.IsEnabled = false;
        ReleaseNotesText.Text = string.Empty;
        UpdateProgressBar.Visibility = Visibility.Collapsed;
        UpdateProgressBar.Value = 0;
        UpdateStatusText.Text = "正在检查更新…";

        var cts = BeginUpdateOperation();
        UpdateResult result;
        try
        {
            result = await service.CheckAsync(cts.Token);
        }
        catch (Exception ex)
        {
            UpdateStatusText.Text = $"检查失败：{ex.Message}";
            return;
        }
        finally
        {
            EndUpdateOperation(cts);
        }

        UpdateStatusText.Text = result.Message;
        if (result.Stage == UpdateStage.UpdateAvailable)
        {
            ReleaseNotesText.Text = string.IsNullOrWhiteSpace(result.ReleaseNotes)
                ? "（该版本没有更新说明）"
                : result.ReleaseNotes;
            InstallUpdateButton.IsEnabled = true;
        }
    }

    private async void OnInstallUpdate(object sender, RoutedEventArgs e)
    {
        if (_updateCts is not null)
        {
            return;
        }

        var service = _context.Update;
        InstallUpdateButton.IsEnabled = false;
        UpdateProgressBar.Visibility = Visibility.Visible;
        UpdateProgressBar.Value = 0;
        UpdateStatusText.Text = "正在下载更新包…";

        var cts = BeginUpdateOperation();
        var progress = new Progress<int>(percent => UpdateProgressBar.Value = percent);
        UpdateResult result;
        try
        {
            result = await service.DownloadAsync(progress, cts.Token);
        }
        catch (Exception ex)
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = $"下载失败：{ex.Message}";
            return;
        }
        finally
        {
            EndUpdateOperation(cts);
        }

        if (result.Stage != UpdateStage.ReadyToInstall)
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = result.Message;
            return;
        }

        UpdateStatusText.Text = "下载完成，正在重启安装…";
        try
        {
            service.ApplyAndRestart();
        }
        catch (Exception ex)
        {
            UpdateProgressBar.Visibility = Visibility.Collapsed;
            UpdateStatusText.Text = $"应用更新失败：{ex.Message}";
        }
    }

    private void OnCancelUpdate(object sender, RoutedEventArgs e)
    {
        _updateCts?.Cancel();
        UpdateStatusText.Text = "正在取消…";
    }

    /// <summary>开一次可取消的更新操作（检查 / 下载都走它；R9：GitHub 挂住时不能永远转圈）。</summary>
    private CancellationTokenSource BeginUpdateOperation()
    {
        var cts = new CancellationTokenSource();
        _updateCts = cts;
        CancelUpdateButton.Visibility = Visibility.Visible;
        return cts;
    }

    private void EndUpdateOperation(CancellationTokenSource cts)
    {
        if (ReferenceEquals(_updateCts, cts))
        {
            _updateCts = null;
        }

        CancelUpdateButton.Visibility = Visibility.Collapsed;
        CheckUpdateButton.IsEnabled = true;
        cts.Dispose();
    }
}
