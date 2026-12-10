using ScreenMate.Core.Themes;

namespace ScreenMate.Tools.ThemeGen;

/// <summary>
/// 设计 token 产物生成器。
///
/// <para>用法：
/// <c>dotnet run --project tools/theme-gen -- --write</c>   写入产物（改了 <c>ThemeTokens</c> 之后跑）；
/// <c>dotnet run --project tools/theme-gen -- --verify</c>  只校验产物与源头一致（CI / check.ps1 用，不写文件）。</para>
///
/// <para>产物：<c>src/frontend/css/tokens.css</c>、<c>src/ScreenMate.App/Themes/{Tokens.Light,Tokens.Dark,Metrics}.xaml</c>。
/// 规范见 <c>docs/design/40-fluent-design-standard.md</c>。</para>
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        var write = args.Contains("--write", StringComparer.Ordinal);
        var verify = args.Contains("--verify", StringComparer.Ordinal);

        if (!write && !verify)
        {
            Console.Error.WriteLine("用法：dotnet run --project tools/theme-gen -- [--write | --verify]");
            return 2;
        }

        var root = FindRepoRoot();
        var targets = new (string RelativePath, string Content)[]
        {
            (Path.Combine("src", "frontend", "css", "tokens.css"), ThemeArtifactWriter.TokensCss()),
            (Path.Combine("src", "ScreenMate.App", "Themes", "Tokens.Light.xaml"), ThemeArtifactWriter.TokensXaml(ThemeVariant.Light)),
            (Path.Combine("src", "ScreenMate.App", "Themes", "Tokens.Dark.xaml"), ThemeArtifactWriter.TokensXaml(ThemeVariant.Dark)),
            (Path.Combine("src", "ScreenMate.App", "Themes", "Tokens.HighContrast.xaml"), ThemeArtifactWriter.HighContrastXaml()),
            (Path.Combine("src", "ScreenMate.App", "Themes", "Metrics.xaml"), ThemeArtifactWriter.MetricsXaml()),
        };

        var drifted = new List<string>();

        foreach (var (relative, content) in targets)
        {
            var path = Path.Combine(root, relative);

            if (write)
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(path, content);
                Console.WriteLine($"已写入 {relative}");
                continue;
            }

            var actual = File.Exists(path) ? File.ReadAllText(path) : string.Empty;
            if (!string.Equals(Normalize(actual), Normalize(content), StringComparison.Ordinal))
            {
                drifted.Add(relative);
            }
        }

        if (verify)
        {
            if (drifted.Count == 0)
            {
                Console.WriteLine("主题产物与源头一致。");
                return 0;
            }

            Console.Error.WriteLine("主题产物与源头不一致（请勿手改产物；改源头后跑 --write）：");
            foreach (var path in drifted)
            {
                Console.Error.WriteLine($"  - {path}");
            }

            return 1;
        }

        return 0;
    }

    /// <summary>换行差异不算漂移（git 的 eol=lf 与 Windows 检出可能不同）。</summary>
    private static string Normalize(string text) => text.Replace("\r\n", "\n", StringComparison.Ordinal);

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "ScreenMate.slnx")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        // dotnet run 时的工作目录就是仓库根。
        return Directory.GetCurrentDirectory();
    }
}
