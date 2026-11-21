namespace ScreenMate.Core.Update;

/// <summary>更新流程的阶段。</summary>
public enum UpdateStage
{
    /// <summary>空闲（尚未检查）。</summary>
    Idle,

    /// <summary>正在检查远端版本。</summary>
    Checking,

    /// <summary>已是最新版本。</summary>
    UpToDate,

    /// <summary>发现新版本，等待用户确认下载。</summary>
    UpdateAvailable,

    /// <summary>正在下载更新包。</summary>
    Downloading,

    /// <summary>下载完成，等待安装（重启时生效）。</summary>
    ReadyToInstall,

    /// <summary>正在应用更新并重启。</summary>
    Installing,

    /// <summary>检查或下载失败。</summary>
    Failed,

    /// <summary>当前环境不支持检查更新（例如不是安装版）。</summary>
    Unsupported,
}

/// <summary>一次更新操作的结果。</summary>
/// <param name="Stage">当前阶段。</param>
/// <param name="Message">给用户看的中文说明。</param>
/// <param name="LatestVersion">发现的新版本号（没有则为 null）。</param>
/// <param name="ReleaseNotes">新版本的更新说明（Markdown 原文，没有则为 null）。</param>
public sealed record UpdateResult(UpdateStage Stage, string Message, string? LatestVersion = null, string? ReleaseNotes = null)
{
    /// <summary>是否失败（UI 用它决定要不要提示错误）。</summary>
    public bool IsFailure => Stage is UpdateStage.Failed or UpdateStage.Unsupported;
}

/// <summary>
/// 应用内更新能力（抽象在 Core，UI 不直接依赖具体更新框架）。
/// </summary>
public interface IUpdateService
{
    /// <summary>当前运行版本（显示用，如 1.0.0）。</summary>
    string CurrentVersion { get; }

    /// <summary>更新源说明（显示用，如「GitHub 仓库 owner/repo」）。</summary>
    string SourceDescription { get; }

    /// <summary>当前环境是否支持检查更新（只有安装版支持）。</summary>
    bool CanCheckForUpdates { get; }

    /// <summary>检查远端是否有新版本。</summary>
    Task<UpdateResult> CheckAsync(CancellationToken cancellationToken = default);

    /// <summary>下载已发现的更新包（下载完等待重启生效）。</summary>
    Task<UpdateResult> DownloadAsync(IProgress<int>? progress = null, CancellationToken cancellationToken = default);

    /// <summary>应用更新并重启（进程不会返回）。</summary>
    void ApplyAndRestart();
}
