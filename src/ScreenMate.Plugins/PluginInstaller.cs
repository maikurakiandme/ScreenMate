using System.IO.Compression;

namespace ScreenMate.Plugins;

/// <summary>插件安装结果。</summary>
/// <param name="Version">装上的插件版本（成功时有值）。</param>
/// <param name="Name">插件显示名（成功时有值）。</param>
public sealed record PluginInstallResult(
    bool Success,
    string PluginId,
    string Message,
    string? Version = null,
    string? Name = null);

/// <summary>安装选项（市场安装 / 升级用；普通导入用默认值）。</summary>
/// <param name="ReplaceExisting">目标已存在时替换（升级）；false 时跟以前一样拒绝。</param>
/// <param name="ExpectedPluginId">期望的插件 id（市场索引里写的那个；装到别的 id 就拒绝）。</param>
/// <param name="ExpectedVersion">期望的版本号（换上去之后要能读回同一个版本，否则回滚）。</param>
/// <param name="ExpectedSha256">期望的包 sha256（先校验再解压）。</param>
public sealed record PluginInstallOptions(
    bool ReplaceExisting = false,
    string? ExpectedPluginId = null,
    string? ExpectedVersion = null,
    string? ExpectedSha256 = null);

/// <summary>插件包哈希（市场索引 <c>sha256</c> 校验用）。</summary>
public static class PluginPackageHash
{
    /// <summary>文件的 SHA-256（小写十六进制）。</summary>
    public static string ComputeSha256(string filePath)
    {
        using var stream = File.OpenRead(filePath);
        using var sha = System.Security.Cryptography.SHA256.Create();
        return Convert.ToHexString(sha.ComputeHash(stream)).ToLowerInvariant();
    }
}

/// <summary>
/// 插件安装器：把 zip 包 / 本地目录安装成用户插件（%APPDATA%\ScreenMate\user-plugins\&lt;id&gt;\）。
/// 纯文件操作，不碰设置与界面；流程见 docs/design/03-plugin-management.md。
/// </summary>
public sealed class PluginInstaller
{
    /// <summary>单个包的文件数上限（防 zip 炸弹）。</summary>
    public const int MaxFileCount = 500;

    /// <summary>单个包解压后的总体积上限（64MB）。</summary>
    public const long MaxTotalBytes = 64L * 1024 * 1024;

    private readonly string _userPluginsRoot;
    private readonly string _stagingRoot;
    private readonly Action<string>? _log;
    private readonly HashSet<string> _reservedIds;

    public PluginInstaller(
        string userPluginsRoot,
        string stagingRoot,
        Action<string>? log = null,
        IEnumerable<string>? reservedIds = null)
    {
        _userPluginsRoot = userPluginsRoot;
        _stagingRoot = stagingRoot;
        _log = log;
        _reservedIds = new HashSet<string>(reservedIds ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>测试注入：换上新目录后、读回校验前调用（抛异常模拟升级中途失败 → 验证回滚）。</summary>
    internal Action<string>? AfterSwapForTest { get; set; }

    /// <summary>插件 id 是否合法（同时用于目录名与卸载路径校验）。</summary>
    public static bool IsValidPluginId(string? id)
        => PluginStandard.IsValidId(id);

    /// <summary>从 zip 包安装插件。</summary>
    public PluginInstallResult InstallFromZip(string zipPath) => InstallFromZip(zipPath, new PluginInstallOptions());

    /// <summary>
    /// 从 zip 包安装 / 升级插件（市场安装与更新走这里）：
    /// 可选先用 sha256 验包，目标已存在时 <see cref="PluginInstallOptions.ReplaceExisting"/> 会走
    /// 「备份旧目录 → 换新 → 校验 → 失败回滚」的升级路径（docs/research/11 §四）。
    /// </summary>
    public PluginInstallResult InstallFromZip(string zipPath, PluginInstallOptions options)
    {
        if (!File.Exists(zipPath))
        {
            return Fail(string.Empty, $"找不到压缩包：{zipPath}");
        }

        if (!string.IsNullOrEmpty(options.ExpectedSha256))
        {
            string actual;
            try
            {
                actual = PluginPackageHash.ComputeSha256(zipPath);
            }
            catch (IOException ex)
            {
                return Fail(options.ExpectedPluginId ?? string.Empty, $"读取压缩包失败：{ex.Message}");
            }

            if (!string.Equals(actual, options.ExpectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                return Fail(options.ExpectedPluginId ?? string.Empty, "插件包校验失败（sha256 不符），已取消安装。");
            }
        }

        var staging = CreateStaging();
        try
        {
            ExtractZip(zipPath, Path.Combine(staging, "package"));
            return InstallFromStaging(staging, options);
        }
        catch (Exception ex)
        {
            return Fail(string.Empty, $"安装失败：{ex.Message}");
        }
        finally
        {
            Cleanup(staging);
        }
    }

    /// <summary>从本地目录安装插件（复制一份到用户插件目录，原目录可随时删）。</summary>
    public PluginInstallResult InstallFromDirectory(string directory)
    {
        if (!Directory.Exists(directory))
        {
            return Fail(string.Empty, $"找不到目录：{directory}");
        }

        var staging = CreateStaging();
        try
        {
            CopyDirectory(directory, Path.Combine(staging, "package"));
            return InstallFromStaging(staging, new PluginInstallOptions());
        }
        catch (Exception ex)
        {
            return Fail(string.Empty, $"安装失败：{ex.Message}");
        }
        finally
        {
            Cleanup(staging);
        }
    }

    /// <summary>卸载用户插件（删除目录）。内置插件不在此目录内，不会被误删。</summary>
    public bool Uninstall(string pluginId, out string message)
    {
        message = string.Empty;

        if (!IsValidPluginId(pluginId))
        {
            message = $"插件 id 非法：{pluginId}";
            return false;
        }

        var root = NormalizeDirectory(_userPluginsRoot);
        var target = Path.GetFullPath(Path.Combine(root, pluginId));
        if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
        {
            message = "插件路径越界，已拒绝。";
            return false;
        }

        if (!Directory.Exists(target))
        {
            message = $"未找到用户插件 {pluginId}。";
            return false;
        }

        Directory.Delete(target, recursive: true);
        _log?.Invoke($"已卸载插件 {pluginId}（{target}）。");
        message = $"已卸载插件 {pluginId}。";
        return true;
    }

    private PluginInstallResult InstallFromStaging(string staging, PluginInstallOptions options)
    {
        var packageRoot = Path.Combine(staging, "package");
        var manifestPath = Path.Combine(packageRoot, "manifest.json");

        if (!File.Exists(manifestPath))
        {
            // 兼容「压缩包里多一层目录」的常见打包方式。
            var candidates = Directory.Exists(packageRoot)
                ? Directory.EnumerateDirectories(packageRoot)
                    .Where(d => File.Exists(Path.Combine(d, "manifest.json")))
                    .ToList()
                : new List<string>();

            if (candidates.Count == 1)
            {
                packageRoot = candidates[0];
                manifestPath = Path.Combine(packageRoot, "manifest.json");
            }
            else if (candidates.Count > 1)
            {
                return Fail(string.Empty, "压缩包内包含多个插件，请一次只安装一个。");
            }
            else
            {
                return Fail(string.Empty, "压缩包内没有 manifest.json。");
            }
        }

        PluginManifest manifest;
        try
        {
            manifest = PluginManifestParser.Parse(File.ReadAllText(manifestPath));
        }
        catch (Exception ex) when (ex is PluginManifestException or System.Text.Json.JsonException)
        {
            return Fail(string.Empty, $"manifest 解析失败：{ex.Message}");
        }

        if (!IsValidPluginId(manifest.Id))
        {
            return Fail(manifest.Id, $"插件 id 非法：{manifest.Id}（只允许小写字母、数字、点、横线、下划线）。");
        }

        if (_reservedIds.Contains(manifest.Id))
        {
            // 内置插件 id 保留：用户插件不能同名覆盖（否则会顶掉内置插件的密钥声明与设置）。
            return Fail(manifest.Id, $"插件 id {manifest.Id} 是内置插件保留 id，请换一个 id。");
        }

        var entry = ResolveInside(packageRoot, manifest.Entry);
        if (entry is null || !File.Exists(entry))
        {
            return Fail(manifest.Id, $"插件入口文件不存在：{manifest.Entry}");
        }

        // 插件是 Web 模块：包里不允许携带原生可执行 / 脚本文件（规范 docs/design/42）。
        var forbidden = FindForbiddenFile(packageRoot);
        if (forbidden is not null)
        {
            return Fail(manifest.Id, $"插件包包含不允许的文件类型：{forbidden}");
        }

        var target = Path.Combine(_userPluginsRoot, manifest.Id);

        if (!string.IsNullOrEmpty(options.ExpectedPluginId)
            && !string.Equals(options.ExpectedPluginId, manifest.Id, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(manifest.Id, $"插件包里的 id（{manifest.Id}）与市场索引（{options.ExpectedPluginId}）不一致，已拒绝安装。");
        }

        if (!string.IsNullOrEmpty(options.ExpectedVersion)
            && !string.Equals(options.ExpectedVersion, manifest.Version, StringComparison.OrdinalIgnoreCase))
        {
            return Fail(manifest.Id, $"插件包里的版本（{manifest.Version}）与市场索引（{options.ExpectedVersion}）不一致，已拒绝安装。");
        }

        var existed = Directory.Exists(target);
        if (existed && !options.ReplaceExisting)
        {
            return Fail(manifest.Id, $"插件 {manifest.Id} 已存在，请先卸载再安装。");
        }

        Directory.CreateDirectory(_userPluginsRoot);

        if (!existed)
        {
            Directory.Move(packageRoot, target);
            _log?.Invoke($"已安装插件 {manifest.Id} → {target}");
            return new PluginInstallResult(true, manifest.Id, $"已安装插件 {manifest.Name}（{manifest.Id}）。", manifest.Version, manifest.Name);
        }

        // 升级路径：备份旧目录 → 换新 → 读回校验 → 失败把旧目录搬回去（docs/research/11 §四）。
        var backup = Path.Combine(_stagingRoot, $"backup-{manifest.Id}-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_stagingRoot);
        try
        {
            Directory.Move(target, backup);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Fail(manifest.Id, $"升级失败（无法备份旧版本，旧版本保持原样）：{ex.Message}");
        }

        try
        {
            Directory.Move(packageRoot, target);
            AfterSwapForTest?.Invoke(target);

            // 读回校验：换上去的目录必须能读出同一个 id 与版本。
            var installed = PluginManifestParser.Parse(File.ReadAllText(Path.Combine(target, "manifest.json")));
            if (!string.Equals(installed.Id, manifest.Id, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(installed.Version, manifest.Version, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("换上新版本后读回的 manifest 不一致。");
            }

            _log?.Invoke($"已升级插件 {manifest.Id} → {target}（v{manifest.Version}）");
            TryDeleteDirectory(backup);
            return new PluginInstallResult(
                true,
                manifest.Id,
                $"已更新插件 {manifest.Name} 到 v{manifest.Version}。",
                manifest.Version,
                manifest.Name);
        }
        catch (Exception ex)
        {
            // 回滚：删掉半成品新目录，把备份搬回去。
            TryDeleteDirectory(target);
            try
            {
                Directory.Move(backup, target);
            }
            catch (Exception rollbackError) when (rollbackError is IOException or UnauthorizedAccessException)
            {
                _log?.Invoke($"回滚旧版本失败（{manifest.Id}）：{rollbackError.Message}（备份在 {backup}）");
                return Fail(manifest.Id, $"升级失败且回滚失败：{ex.Message}（旧版本备份留在 {backup}）");
            }

            _log?.Invoke($"插件 {manifest.Id} 升级失败，已回滚到旧版本：{ex.Message}");
            return Fail(manifest.Id, $"升级失败，已回滚到旧版本：{ex.Message}");
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            if (Directory.Exists(path))
            {
                Directory.Delete(path, recursive: true);
            }
        }
        catch (Exception)
        {
            // 备份 / 半成品删不掉不影响安装结果（都在暂存目录里）。
        }
    }

    /// <summary>扫描插件包里的文件类型黑名单（可执行/脚本/链接文件）；返回第一个违规的相对路径。</summary>
    private static string? FindForbiddenFile(string packageRoot)
    {
        foreach (var file in Directory.EnumerateFiles(packageRoot, "*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(file);
            if (!string.IsNullOrEmpty(extension) && PluginStandard.ForbiddenPackageExtensions.Contains(extension))
            {
                return Path.GetRelativePath(packageRoot, file);
            }
        }

        return null;
    }

    private string CreateStaging()
    {
        // 暂存目录不放进 user-plugins：加载器会扫描那里，半成品会被当成插件。
        var staging = Path.Combine(_stagingRoot, "install-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        return staging;
    }

    private void ExtractZip(string zipPath, string destRoot)
    {
        Directory.CreateDirectory(destRoot);
        var destFull = NormalizeDirectory(destRoot);

        using var archive = ZipFile.OpenRead(zipPath);
        var count = 0;
        long total = 0;

        foreach (var entry in archive.Entries)
        {
            count++;
            if (count > MaxFileCount)
            {
                throw new InvalidOperationException($"压缩包文件数超过上限（{MaxFileCount}）。");
            }

            total += entry.Length;
            if (total > MaxTotalBytes)
            {
                throw new InvalidOperationException("压缩包解压后体积超过上限（64MB）。");
            }

            var full = Path.GetFullPath(Path.Combine(destFull, entry.FullName));

            // 前缀判断必须带目录分隔符：只比 destFull 的话，兄弟目录 dest-evil 也会被当成「在包内」
            // （zip slip 的一种变体）。
            var root = destFull.EndsWith(Path.DirectorySeparatorChar)
                ? destFull
                : destFull + Path.DirectorySeparatorChar;

            if (!full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(full, destFull, StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"压缩包含非法路径：{entry.FullName}");
            }

            if (entry.FullName.EndsWith('/') || entry.FullName.EndsWith('\\'))
            {
                Directory.CreateDirectory(full);
                continue;
            }

            var parent = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            using var input = entry.Open();
            using var output = File.Create(full);
            input.CopyTo(output);
        }
    }

    private void CopyDirectory(string source, string dest)
    {
        var sourceFull = Path.GetFullPath(source);
        Directory.CreateDirectory(dest);

        var count = 0;
        long total = 0;

        foreach (var file in Directory.EnumerateFiles(sourceFull, "*", SearchOption.AllDirectories))
        {
            // 跳过符号链接/联接点，避免把包外的目标复制进来。
            if ((File.GetAttributes(file) & FileAttributes.ReparsePoint) != 0)
            {
                continue;
            }

            count++;
            if (count > MaxFileCount)
            {
                throw new InvalidOperationException($"插件目录文件数超过上限（{MaxFileCount}）。");
            }

            total += new FileInfo(file).Length;
            if (total > MaxTotalBytes)
            {
                throw new InvalidOperationException("插件目录体积超过上限（64MB）。");
            }

            var target = Path.Combine(dest, Path.GetRelativePath(sourceFull, file));
            var parent = Path.GetDirectoryName(target);
            if (!string.IsNullOrEmpty(parent))
            {
                Directory.CreateDirectory(parent);
            }

            File.Copy(file, target, overwrite: true);
        }
    }

    /// <summary>把相对路径解析为绝对路径，并确保结果仍在 root 之内（防 manifest/包内路径越界）。</summary>
    private static string? ResolveInside(string root, string relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
        {
            return null;
        }

        var rootFull = NormalizeDirectory(root);
        var full = Path.GetFullPath(Path.Combine(rootFull, relative));
        return full.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    private static string NormalizeDirectory(string path)
        => Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

    private void Cleanup(string staging)
    {
        try
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
        catch (Exception ex)
        {
            // 暂存目录清理失败不影响安装结果，只留个记录。
            _log?.Invoke($"清理暂存目录失败（{staging}）：{ex.Message}");
        }
    }

    private static PluginInstallResult Fail(string pluginId, string message)
        => new(false, pluginId, message);
}
