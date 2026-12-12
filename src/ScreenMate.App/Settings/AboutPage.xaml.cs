using System.IO;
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

    /// <summary>更新说明的兜底文案（随包文件缺失时用）。</summary>
    private const string NoReleaseNotesText = "本构建没有随包的更新说明。正式版每次发版的说明都会随包带上。";

    /// <summary>随包的更新说明（打包时从 CHANGELOG.md 拷来，见 tools/pack.ps1）。</summary>
    private readonly string _bundledNotes;

    public AboutPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        _bundledNotes = LoadBundledNotes();
        ReleaseNotesText.Text = _bundledNotes;
        VersionText.Text = _context.Update.CurrentVersion;
        UpdateSourceText.Text = _context.Update.SourceDescription;
        UpdateStatusText.Text = _context.Update.CanCheckForUpdates
            ? "点击「检查更新」查询最新版本。"
            : "当前不是安装版（例如从目录直接运行），无法检查更新。";
    }

    public string Title => "关于";

    /// <inheritdoc />
    public string? Description => "当前版本、更新源、更新说明与开发者工具。";

    public void Load(AppSettings settings)
    {
    }

    public void Capture(AppSettings settings)
    {
    }

    public void OnShown()
    {
        RefreshDevSection();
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
        ReleaseNotesText.Text = _bundledNotes;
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
            // 有新版本：先展示「新版本改了什么」，底下接当前随包的说明（常驻，不再是一片空白）。
            var notes = string.IsNullOrWhiteSpace(result.ReleaseNotes)
                ? "（该版本没有随包的更新说明）"
                : result.ReleaseNotes;
            ReleaseNotesText.Text = $"【新版本 {result.LatestVersion} 的更新说明】\n\n{notes}\n\n"
                + "──────────\n\n【当前版本的更新说明】\n\n" + _bundledNotes;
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

    /// <summary>打开日志目录（从托盘菜单移过来的，2026-12-12）。</summary>
    private void OnOpenLogDirectory(object sender, RoutedEventArgs e)
    {
        _context.OpenLogDirectory?.Invoke();
    }

    /// <summary>模拟副屏开关：开发工具，立即生效（不走草稿）。</summary>
    private void OnSimulationChanged(object sender, RoutedEventArgs e)
    {
        _context.SetSimulation?.Invoke(SimulationBox.IsChecked == true);
        RefreshDevSection();
    }

    private void RefreshDevSection()
    {
        var enabled = _context.SimulationEnabled?.Invoke() == true;
        if (SimulationBox.IsChecked != enabled)
        {
            SimulationBox.IsChecked = enabled;
        }

        DevHint.Text = enabled
            ? "模拟副屏开着：副屏是模拟的，接管形态是窗口化预览。"
            : "关着：按真实显示器接管。";
    }

    /// <summary>
    /// 随包更新说明的**最新一次**：打包时把仓库的 CHANGELOG.md 拷进发布目录（tools/pack.ps1），
    /// 开发构建走 csproj 的 Content 拷贝；取第一个版本段，再经 <c>ReleaseNotesFormatter</c> 清洗
    /// （去 Markdown 标记，保留结构）。没有就显示兜底文案。
    ///
    /// <para>为什么只取一段（2026-12-12 用户要求）：整份 CHANGELOG 连前言带历史全倒给用户，
    /// 既长又把内部注记暴露了出去；历史在仓库里，用户要看的是「这次改了什么」。</para>
    /// </summary>
    private static string LoadBundledNotes()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
            return File.Exists(path)
                ? ReleaseNotesFormatter.Normalize(ReleaseNotesFormatter.LatestSection(File.ReadAllText(path)))
                : NoReleaseNotesText;
        }
        catch (Exception)
        {
            return NoReleaseNotesText;
        }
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
