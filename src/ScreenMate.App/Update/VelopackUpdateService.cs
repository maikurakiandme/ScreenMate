using ScreenMate.Core.Diagnostics;
using ScreenMate.Core.Startup;
using ScreenMate.Core.Update;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace ScreenMate.App.Update;

/// <summary>
/// 基于 Velopack 的更新实现：查版本 → 下载 → 覆盖安装并重启。
/// </summary>
/// <remarks>
/// 更新源有两种：
/// <list type="bullet">
/// <item>GitHub 仓库（<c>owner/repo</c> 或 github.com URL）：读每个 Release 里的
/// <c>releases.{channel}.json</c> 索引，再从同一 Release 下载 nupkg。</item>
/// <item>本地目录 / 自建 URL：<c>--update-source</c> 指定，用于不依赖 GitHub 的联调。</item>
/// </list>
/// </remarks>
public sealed class VelopackUpdateService : IUpdateService
{
    private readonly IAppLog _log;
    private readonly Func<UpdateManager> _createManager;
    private readonly string _sourceDescription;
    private readonly TimeSpan _minimumCheckInterval;
    private UpdateInfo? _pending;
    private DateTime _lastCheckUtc = DateTime.MinValue;

    /// <summary>应用更新前的清理回调（还原托管窗口等；更新走进程直接退出，不经过 OnExit）。</summary>
    public Action? BeforeApply { get; set; }

    private VelopackUpdateService(
        IAppLog log,
        Func<UpdateManager> createManager,
        string sourceDescription,
        TimeSpan minimumCheckInterval)
    {
        _log = log;
        _createManager = createManager;
        _sourceDescription = sourceDescription;
        _minimumCheckInterval = minimumCheckInterval;
    }

    /// <summary>以 GitHub 仓库为更新源。</summary>
    public static VelopackUpdateService ForGitHubRepository(string ownerAndRepo, IAppLog log)
        => new(
            log,
            () => new UpdateManager(new GithubSource(ownerAndRepo, accessToken: null, prerelease: false)),
            $"GitHub 仓库 {ownerAndRepo}",
            UpdateConfiguration.MinimumCheckInterval);

    /// <summary>以本地目录或自建 URL 为更新源（联调用）。</summary>
    public static VelopackUpdateService ForFeed(string urlOrPath, IAppLog log)
        => new(
            log,
            () => new UpdateManager(urlOrPath),
            $"自定义更新源 {urlOrPath}",
            TimeSpan.Zero);

    /// <summary>
    /// 按命令行参数创建更新服务（2026-12-13 从组合根抽出）。
    /// 默认走 GitHub 仓库；<c>--update-source &lt;路径或URL&gt;</c> 可临时指向本地目录 / 自建源，
    /// 用于不依赖 GitHub 的联调（见 docs/design/11-auto-update.md）。
    /// </summary>
    public static VelopackUpdateService FromOptions(CommandLineOptions options, IAppLog? log)
    {
        var appLog = log ?? (IAppLog)new ConsoleAppLog();
        var source = options.UpdateSource;
        if (!string.IsNullOrWhiteSpace(source))
        {
            appLog.Info($"使用自定义更新源：{source}");
            return ForFeed(source, appLog);
        }

        return ForGitHubRepository(UpdateConfiguration.Repository, appLog);
    }

    public string CurrentVersion => UpdateConfiguration.CurrentVersion;

    public string SourceDescription => _sourceDescription;

    public bool CanCheckForUpdates
    {
        get
        {
            try
            {
                return _createManager().IsInstalled;
            }
            catch (Exception ex)
            {
                _log.Error("无法确定安装状态", ex);
                return false;
            }
        }
    }

    public async Task<UpdateResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        if (!CanCheckForUpdates)
        {
            return new UpdateResult(UpdateStage.Unsupported, "当前不是安装版，无法检查更新。");
        }

        if (DateTime.UtcNow - _lastCheckUtc < _minimumCheckInterval)
        {
            return new UpdateResult(UpdateStage.Idle, "刚检查过，请稍后再试。");
        }

        try
        {
            var manager = _createManager();
            _log.Info($"检查更新：{_sourceDescription}");
            // Velopack 的 HTTP 不设超时（实测挂过 12 分钟）→ 自己给 30s 上限，token 让 UI 可取消。
            var info = await manager.CheckForUpdatesAsync()
                .WaitAsync(UpdateConfiguration.CheckTimeout, cancellationToken).ConfigureAwait(false);
            _lastCheckUtc = DateTime.UtcNow;

            if (info is null)
            {
                _log.Info("已是最新版本。");
                return new UpdateResult(UpdateStage.UpToDate, $"已是最新版本（{CurrentVersion}）。");
            }

            _pending = info;
            var version = info.TargetFullRelease.Version?.ToString() ?? "未知版本";
            var notes = info.TargetFullRelease.NotesMarkdown;
            _log.Info($"发现新版本 {version}。");
            return new UpdateResult(UpdateStage.UpdateAvailable, $"发现新版本 {version}。", version, notes);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateResult(UpdateStage.Failed, "检查已取消。");
        }
        catch (TimeoutException)
        {
            _log.Warn($"检查更新超时（{UpdateConfiguration.CheckTimeout.TotalSeconds:0} 秒未响应）。");
            return new UpdateResult(UpdateStage.Failed, "检查更新超时（30 秒未响应）——多半是网络问题，请稍后重试。");
        }
        catch (Exception ex)
        {
            // 底层自己的超时会抛 TaskCanceledException（不是我们取消的）→ 归入网络异常。
            _log.Error("检查更新失败", ex);
            return new UpdateResult(UpdateStage.Failed, Describe(ex));
        }
    }

    public async Task<UpdateResult> DownloadAsync(IProgress<int>? progress = null, CancellationToken cancellationToken = default)
    {
        if (_pending is null)
        {
            return new UpdateResult(UpdateStage.Failed, "没有待下载的更新，请先检查更新。");
        }

        try
        {
            var manager = _createManager();
            _log.Info("开始下载更新包…");
            // 取消要立刻生效：即使底层不观察 token，WaitAsync 也会先停止等待（在途下载会被丢弃）。
            await manager.DownloadUpdatesAsync(_pending, p => progress?.Report(p), cancellationToken)
                .WaitAsync(cancellationToken).ConfigureAwait(false);
            var version = _pending.TargetFullRelease.Version?.ToString() ?? "新版本";
            _log.Info($"更新包下载完成：{version}。");
            return new UpdateResult(UpdateStage.ReadyToInstall, "下载完成，重启后生效。", version, _pending.TargetFullRelease.NotesMarkdown);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            return new UpdateResult(UpdateStage.Failed, "下载已取消。");
        }
        catch (Exception ex)
        {
            _log.Error("下载更新失败", ex);
            return new UpdateResult(UpdateStage.Failed, Describe(ex));
        }
    }

    public void ApplyAndRestart()
    {
        if (_pending is null)
        {
            throw new InvalidOperationException("没有待应用的更新。");
        }

        var manager = _createManager();
        _log.Info("应用更新并重启。");
        try
        {
            BeforeApply?.Invoke();
        }
        catch (Exception ex)
        {
            _log.Warn($"更新前清理失败（不影响更新）：{ex.Message}");
        }

        manager.ApplyUpdatesAndRestart(_pending);
    }

    /// <summary>把底层异常翻译成用户看得懂的一句话。</summary>
    private static string Describe(Exception ex)
    {
        var message = ex.Message ?? string.Empty;

        if (ex is System.Net.Http.HttpRequestException || ex is TaskCanceledException || ex is TimeoutException)
        {
            return "网络异常，请检查网络后重试。";
        }

        if (message.Contains("rate limit", StringComparison.OrdinalIgnoreCase)
            || message.Contains("403", StringComparison.Ordinal))
        {
            return "检查过于频繁（GitHub 限流），请稍后再试。";
        }

        if (message.Contains("not installed", StringComparison.OrdinalIgnoreCase)
            || message.Contains("404", StringComparison.Ordinal))
        {
            return "当前不是安装版，或更新源地址不可用。";
        }

        return string.IsNullOrWhiteSpace(message) ? "操作失败。" : $"操作失败：{message}";
    }
}

/// <summary>把 Velopack 的日志转接到我们自己的日志（%APPDATA%\ScreenMate\logs）。</summary>
public sealed class VelopackLogAdapter : IVelopackLogger
{
    private readonly IAppLog? _log;

    public VelopackLogAdapter(IAppLog? log)
    {
        _log = log;
    }

    public void Log(VelopackLogLevel logLevel, string? message, Exception? exception)
    {
        if (_log is null)
        {
            return;
        }

        var text = string.IsNullOrWhiteSpace(message) ? string.Empty : message;
        switch (logLevel)
        {
            case VelopackLogLevel.Error:
            case VelopackLogLevel.Critical:
                _log.Error(text, exception);
                break;
            case VelopackLogLevel.Warning:
                _log.Warn(text);
                break;
            default:
                _log.Info(text);
                break;
        }
    }
}
