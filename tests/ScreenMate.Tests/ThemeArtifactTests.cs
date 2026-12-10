using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using ScreenMate.Core.Themes;

namespace ScreenMate.Tests;

/// <summary>
/// **产物一致性**：CSS 与 XAML 必须与 Core 的 token 表逐项一致。
///
/// <para>为什么要有这一层：token 的源头在 Core（可单测），但真正生效的是手写的
/// <c>tokens.css</c> 与 <c>Themes/*.xaml</c>。改了源头忘了改产物 → 界面「看着没生效」，
/// 而且这种错肉眼极难发现（尤其颜色差一点点）。</para>
///
/// <para>测试读的是**构建时复制到输出目录的副本**（见 ScreenMate.Tests.csproj 的 theme/ 项）。</para>
/// </summary>
public sealed class ThemeArtifactTests
{
    private static string ArtifactPath(string fileName)
        => Path.Combine(AppContext.BaseDirectory, "theme", fileName);

    private static string ReadArtifact(string fileName)
    {
        var path = ArtifactPath(fileName);
        Assert.True(File.Exists(path), $"缺少产物文件：{path}");
        return File.ReadAllText(path);
    }

    private static Dictionary<string, string> ParseCssVariables(string css)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Match match in Regex.Matches(css, @"--([a-z0-9-]+)\s*:\s*([^;]+);"))
        {
            result[match.Groups[1].Value] = match.Groups[2].Value.Trim();
        }

        return result;
    }

    private static XDocument LoadXaml(string fileName)
        => XDocument.Parse(ReadArtifact(fileName));

    /// <summary>XAML 的 <c>x:Key</c> 属性名（带 x 命名空间）。</summary>
    private static readonly XName KeyAttribute = XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml");

    private static string? BrushColor(XDocument doc, string key)
    {
        var element = doc.Root!
            .Elements()
            .FirstOrDefault(e => (string?)e.Attribute(KeyAttribute) == key);

        var color = element?.Attribute("Color");
        return color?.Value;
    }

    private static string? ElementValue(XDocument doc, string key)
    {
        var element = doc.Root!
            .Elements()
            .FirstOrDefault(e => (string?)e.Attribute(KeyAttribute) == key);

        return element?.Value.Trim();
    }

    private static bool HasKey(XDocument doc, string key)
        => doc.Root!.Elements().Any(e => (string?)e.Attribute(KeyAttribute) == key);

    [Fact]
    public void CssContainsEveryColorTokenWithTheDarkValue()
    {
        var variables = ParseCssVariables(ReadArtifact("tokens.css"));

        foreach (var token in ThemeTokens.Colors)
        {
            var name = ThemeNaming.ToCssVariable(token.Name).TrimStart('-');
            Assert.True(variables.ContainsKey(name), $"tokens.css 缺少颜色 token：--{name}");

            Assert.True(
                ThemeColor.TryParse(variables[name], out var actual),
                $"--{name} 的值不是合法颜色：{variables[name]}");
            Assert.Equal(token.Dark, actual);
        }
    }

    [Fact]
    public void CssContainsEveryNumberToken()
    {
        var variables = ParseCssVariables(ReadArtifact("tokens.css"));

        foreach (var token in ThemeTokens.Numbers)
        {
            var name = ThemeNaming.ToCssVariable(token.Name).TrimStart('-');
            Assert.True(variables.ContainsKey(name), $"tokens.css 缺少数值 token：--{name}");

            var expected = token.Unit.Length == 0
                ? token.Value.ToString(CultureInfo.InvariantCulture)
                : token.Value.ToString(CultureInfo.InvariantCulture) + token.Unit;

            Assert.Equal(expected, variables[name]);
        }
    }

    [Fact]
    public void CssContainsEveryTextToken()
    {
        var variables = ParseCssVariables(ReadArtifact("tokens.css"));

        foreach (var token in ThemeTokens.Texts)
        {
            var name = ThemeNaming.ToCssVariable(token.Name).TrimStart('-');
            Assert.True(variables.ContainsKey(name), $"tokens.css 缺少文本 token：--{name}");
            Assert.Equal(token.Value, variables[name]);
        }
    }

    [Fact]
    public void CssHasNoUnknownTokens()
    {
        // 反向检查：产物里不能有 Core 之外的 token（否则说明有人手写了 CSS 变量，绕过了源头）。
        var variables = ParseCssVariables(ReadArtifact("tokens.css"));
        var known = ThemeTokens.Colors.Select(c => ThemeNaming.ToCssVariable(c.Name).TrimStart('-'))
            .Concat(ThemeTokens.Numbers.Select(n => ThemeNaming.ToCssVariable(n.Name).TrimStart('-')))
            .Concat(ThemeTokens.Texts.Select(t => ThemeNaming.ToCssVariable(t.Name).TrimStart('-')))
            .ToHashSet(StringComparer.Ordinal);

        foreach (var name in variables.Keys)
        {
            Assert.True(known.Contains(name), $"tokens.css 里有源头之外的 token：--{name}");
        }
    }

    [Theory]
    [InlineData("Tokens.Light.xaml", ThemeVariant.Light)]
    [InlineData("Tokens.Dark.xaml", ThemeVariant.Dark)]
    public void XamlDictionariesMatchTheTokenTable(string fileName, ThemeVariant variant)
    {
        var doc = LoadXaml(fileName);

        foreach (var token in ThemeTokens.Colors)
        {
            var key = ThemeNaming.ToBrushKey(token.Name);
            var expected = (variant == ThemeVariant.Light ? token.Light : token.Dark).ToHexArgb();

            Assert.True(HasKey(doc, key), $"{fileName} 缺少画刷：{key}");
            Assert.Equal(expected, BrushColor(doc, key));
        }
    }

    [Fact]
    public void HighContrastDictionaryCoversEveryColorTokenWithoutLiterals()
    {
        var text = ReadArtifact("Tokens.HighContrast.xaml");
        var doc = LoadXaml("Tokens.HighContrast.xaml");

        foreach (var token in ThemeTokens.Colors)
        {
            var key = ThemeNaming.ToBrushKey(token.Name);
            Assert.True(HasKey(doc, key), $"Tokens.HighContrast.xaml 缺少画刷：{key}");

            var color = BrushColor(doc, key);
            Assert.NotNull(color);
            Assert.Contains("SystemColors.", color, StringComparison.Ordinal);
            Assert.DoesNotContain("#", color, StringComparison.Ordinal);
        }

        // 高对比度的取值只能来自系统色 —— 产物里不许出现任何十六进制颜色。
        Assert.DoesNotContain("#", text, StringComparison.Ordinal);
    }

    [Fact]
    public void MetricsDictionaryMatchesTheTokenTable()
    {
        var doc = LoadXaml("Metrics.xaml");

        foreach (var token in ThemeTokens.Numbers)
        {
            var key = ThemeNaming.ToNumberKey(token.Name);
            Assert.True(HasKey(doc, key), $"Metrics.xaml 缺少数值：{key}");

            var actual = ElementValue(doc, key);
            Assert.NotNull(actual);
            Assert.True(
                double.TryParse(actual, NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed),
                $"{key} 的值不是数字：{actual}");
            Assert.Equal(token.Value, parsed);
        }
    }

    [Fact]
    public void RadiusTokensAlsoProvideCornerRadiusResources()
    {
        var doc = LoadXaml("Metrics.xaml");

        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Radius", StringComparison.Ordinal)))
        {
            var key = token.Name + "Corner";
            Assert.True(HasKey(doc, key), $"Metrics.xaml 缺少圆角资源：{key}");
            Assert.Equal(token.Value.ToString(CultureInfo.InvariantCulture), ElementValue(doc, key));
        }
    }

    [Fact]
    public void SpacingTokensAlsoProvideThicknessResources()
    {
        var doc = LoadXaml("Metrics.xaml");

        foreach (var token in ThemeTokens.Numbers.Where(n => n.Name.StartsWith("Space", StringComparison.Ordinal)))
        {
            var key = token.Name + "Margin";
            Assert.True(HasKey(doc, key), $"Metrics.xaml 缺少间距 Thickness：{key}");
            Assert.Equal(token.Value.ToString(CultureInfo.InvariantCulture), ElementValue(doc, key));
        }
    }

    [Fact]
    public void FontFamilyResourcesExist()
    {
        var doc = LoadXaml("Metrics.xaml");

        Assert.True(HasKey(doc, "FontFamilyText"));
        Assert.True(HasKey(doc, "FontFamilyDisplay"));
    }

    // ---- WPF 侧的“引用完整性” ------------------------------------------------
    // App 层没有自动化测试，XAML 里写错资源键 / 类型只有真机才炸得出。
    // 这里把两类错变成红灯：
    // ① 引用了不存在的资源键 → 启动就 XamlParseException（真机事故：设置窗口打不开）；
    // ② 引用了**类型不对**的资源 → 同样 XamlParseException
    //    （真机事故：FontWeight 拿到 Double 的 600 → “600 不是有效值”）。

    private static readonly Dictionary<string, string> PropertyToElementType = new(StringComparer.Ordinal)
    {
        ["FontWeight"] = "FontWeight",
        ["FontSize"] = "Double",
        ["CornerRadius"] = "CornerRadius",
        ["Margin"] = "Thickness",
        ["Padding"] = "Thickness",
        ["BorderThickness"] = "Thickness",
        ["Height"] = "Double",
        ["Width"] = "Double",
    };

    private static IEnumerable<string> AppXamlFiles()
        => Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "xaml"), "*.xaml", SearchOption.AllDirectories);

    private static Dictionary<string, string> ResourceTypes()
    {
        var types = new Dictionary<string, string>(StringComparer.Ordinal);

        // 扫 Themes/ 下的**全部**字典（不只是四个）：新增字典时不必改测试，
        // 否则新字典里定义的资源会被误报成「引用了不存在的资源键」。
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "theme"), "*.xaml"))
        {
            var doc = XDocument.Parse(File.ReadAllText(file));
            foreach (var element in doc.Root!.Elements())
            {
                var key = (string?)element.Attribute(KeyAttribute);
                if (!string.IsNullOrEmpty(key))
                {
                    types[key] = element.Name.LocalName;
                }
            }
        }

        return types;
    }

    [Fact]
    public void ArtifactsMatchTheGenerator()
    {
        // 产物是**生成**出来的（tools/theme-gen）：手改产物 = 下次重新生成时被覆盖，
        // 而「手改过」这件事只有这里能发现。改了 ThemeTokens 之后跑 `theme-gen` 的 write 参数。
        var expected = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["tokens.css"] = ThemeArtifactWriter.TokensCss(),
            ["Tokens.Light.xaml"] = ThemeArtifactWriter.TokensXaml(ThemeVariant.Light),
            ["Tokens.Dark.xaml"] = ThemeArtifactWriter.TokensXaml(ThemeVariant.Dark),
            ["Tokens.HighContrast.xaml"] = ThemeArtifactWriter.HighContrastXaml(),
            ["Metrics.xaml"] = ThemeArtifactWriter.MetricsXaml(),
        };

        foreach (var (fileName, content) in expected)
        {
            var actual = ReadArtifact(fileName).Replace("\r\n", "\n", StringComparison.Ordinal);
            Assert.True(
                string.Equals(actual, content.Replace("\r\n", "\n", StringComparison.Ordinal), StringComparison.Ordinal),
                $"{fileName} 与生成器输出不一致（请勿手改产物；改源头后重新生成）");
        }
    }

    [Fact]
    public void EveryDynamicResourceKeyExists()
    {
        var types = ResourceTypes();
        var missing = new List<string>();

        foreach (var file in AppXamlFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(text, @"\{(?:Dynamic|Static)Resource\s+([A-Za-z0-9_.]+)\}"))
            {
                var key = match.Groups[1].Value;
                if (!types.ContainsKey(key))
                {
                    missing.Add($"{Path.GetFileName(file)} → {key}");
                }
            }
        }

        Assert.True(missing.Count == 0, "XAML 引用了不存在的资源键：\n" + string.Join("\n", missing));
    }

    [Fact]
    public void MotionTokensReferencedFromXamlExist()
    {
        // 动效的时长 / 曲线走标记扩展（Storyboard 不是 DependencyObject，用不了 DynamicResource），
        // token 名写错 = XAML 解析时抛异常 → 设置窗口直接打不开。App 层没自动化测试，只能在这里兜。
        var numbers = ThemeTokens.Numbers.Select(n => n.Name).ToHashSet(StringComparer.Ordinal);
        var texts = ThemeTokens.Texts.Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        var problems = new List<string>();

        foreach (var file in AppXamlFiles())
        {
            var text = File.ReadAllText(file);

            foreach (Match match in Regex.Matches(text, @"\{[A-Za-z0-9_]+:MotionDuration\s+Token=([A-Za-z0-9]+)\}"))
            {
                if (!numbers.Contains(match.Groups[1].Value))
                {
                    problems.Add($"{Path.GetFileName(file)}：MotionDuration 引用了不存在的时长 token {match.Groups[1].Value}");
                }
            }

            foreach (Match match in Regex.Matches(text, @"\{[A-Za-z0-9_]+:MotionEasing\s+Token=([A-Za-z0-9]+)\}"))
            {
                if (!texts.Contains(match.Groups[1].Value))
                {
                    problems.Add($"{Path.GetFileName(file)}：MotionEasing 引用了不存在的缓动 token {match.Groups[1].Value}");
                }
            }
        }

        Assert.True(problems.Count == 0, "XAML 里的动效 token 名有错：\n" + string.Join("\n", problems));
    }

    [Fact]
    public void GridDefinitionsOnlyTakeGridLengthResources()
    {
        // 真机事故（2026-12-10）：ColumnDefinition.Width 是 GridLength，
        // 丢一个 Double 资源给它 → XamlParseException → 设置窗口直接打不开。
        // 上面的类型表只比「属性名 ↔ 资源元素类型」，管不到「同一个属性名在不同元素上类型不同」。
        var types = ResourceTypes();
        var problems = new List<string>();

        foreach (var file in AppXamlFiles())
        {
            var text = File.ReadAllText(file);
            var pattern = @"<(ColumnDefinition|RowDefinition)\b[^>]*\b(Width|Height)=""\{(?:Dynamic|Static)Resource\s+([A-Za-z0-9_.]+)\}""";

            foreach (Match match in Regex.Matches(text, pattern))
            {
                var key = match.Groups[3].Value;
                if (types.TryGetValue(key, out var actual)
                    && !string.Equals(actual, "GridLength", StringComparison.Ordinal))
                {
                    problems.Add($"{Path.GetFileName(file)}：{match.Groups[1].Value}.{match.Groups[2].Value} 引用了 {key}（{actual}），应为 GridLength");
                }
            }
        }

        Assert.True(problems.Count == 0, "网格定义的 Width/Height 引用了非 GridLength 资源：\n" + string.Join("\n", problems));
    }

    [Fact]
    public void SetterResourceTypesMatchThePropertiesTheySet()
    {
        // 回归（2026-12-10 冒烟）：Setter 把 Double 资源（StrokeWidthThinValue）给了 BorderThickness（Thickness）
        // → 设置窗口一打开就 InvalidOperationException。
        // 下面的属性扫描只认「属性="{DynamicResource …}"」写法，认不出 Setter 的 Property / Value 一对。
        var types = ResourceTypes();
        var problems = new List<string>();

        foreach (var file in AppXamlFiles())
        {
            var text = File.ReadAllText(file);
            var pattern = "<Setter\\s+Property=\"([A-Za-z]+)\"\\s+Value=\"\\{DynamicResource\\s+([A-Za-z0-9_.]+)\\}\"";

            foreach (Match match in Regex.Matches(text, pattern))
            {
                var property = match.Groups[1].Value;
                var key = match.Groups[2].Value;

                if (!PropertyToElementType.TryGetValue(property, out var expected))
                {
                    continue;
                }

                if (!types.TryGetValue(key, out var actual))
                {
                    continue; // 缺失由另一个用例报。
                }

                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                {
                    problems.Add($"{Path.GetFileName(file)}：Setter {property} 引用了 {key}（{actual}），应为 {expected}");
                }
            }
        }

        Assert.True(problems.Count == 0, "Setter 的资源类型与属性不匹配：\n" + string.Join("\n", problems));
    }

    [Fact]
    public void ResourceTypesMatchThePropertiesThatUseThem()
    {
        var types = ResourceTypes();
        var problems = new List<string>();

        foreach (var file in AppXamlFiles())
        {
            var text = File.ReadAllText(file);
            foreach (Match match in Regex.Matches(text, @"([A-Za-z]+)=""\{DynamicResource\s+([A-Za-z0-9_.]+)\}"""))
            {
                var property = match.Groups[1].Value;
                var key = match.Groups[2].Value;

                if (!PropertyToElementType.TryGetValue(property, out var expected))
                {
                    continue;
                }

                if (!types.TryGetValue(key, out var actual))
                {
                    continue; // 缺失由上一个用例报。
                }

                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                {
                    problems.Add($"{Path.GetFileName(file)}：{property} 引用了 {key}（{actual}），应为 {expected}");
                }
            }
        }

        Assert.True(problems.Count == 0, "资源类型与属性不匹配：\n" + string.Join("\n", problems));
    }
}
