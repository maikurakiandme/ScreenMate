using System.Globalization;
using System.Text;

namespace ScreenMate.Core.Themes;

/// <summary>
/// 设计 token **产物生成器**：把 <see cref="ThemeTokens" /> 写成 CSS 与 XAML。
///
/// <para><b>为什么改成生成</b>（docs/design/38 当年选了「手写产物 + 单测校验」）：
/// token 从 40 个涨到 90 个、产物从 2 份涨到 4 份之后，手写两处必然漂，
/// 而漂移的代价是「界面看着没生效」这种肉眼极难查的错。
/// 现在产物只有一个来源：<c>tools/theme-gen --write</c>；<c>--verify</c> 在 CI 里断言产物没被手改。</para>
///
/// <para>纯函数（输入 token 表、输出字符串），所以可以直接被单测断言。</para>
/// </summary>
public static class ThemeArtifactWriter
{
    /// <summary>产物文件里统一的开头注释（XAML 注释里不能出现连续两个连字符，命令写法要避开）。</summary>
    private const string Header =
        "<!--\n" +
        "  ScreenMate 设计 token —— 产物，不是源头（由 tools/theme-gen 生成，请勿手改）。\n" +
        "  源头：src/ScreenMate.Core/Themes/ThemeTokens.cs；规范：docs/design/40-fluent-design-standard.md。\n" +
        "  改了源头之后：用 tools/theme-gen 重新生成（参数 write）。\n" +
        "-->";

    /// <summary>组合用 CornerRadius（药丸 / 圆形：WPF 侧**不能**用 <c>RadiusCircular</c>）。</summary>
    /// <remarks>
    /// 官方 <c>borderRadiusCircular = 10000px</c> 在浏览器里会被夹到半高，但在 **WPF 的 Border 上不会**：
    /// 它按 10000 的半径画弧，结果是一个**椭圆**（2026-12-10 真机目检发现，开关轨道变成奇怪的椭圆）。
    /// 所以 WPF 侧的药丸 / 圆形一律用「半高」资源，由度量 token 派生，不手写数值。
    /// </remarks>
    private static readonly (string Key, string FromToken, string Comment)[] RadiusComposites =
    [
        ("ToggleTrackCorner", "ToggleTrackHeight", "开关轨道圆角 = 轨道高的一半（药丸）"),
        ("ToggleThumbCorner", "ToggleThumbSize", "开关滑块圆角 = 滑块直径的一半（正圆）"),
    ];

    /// <summary>组合用 Thickness（不是 token，是几个间距 token 的组合；页面直接引用，省得每处重写）。</summary>
    private static readonly (string Key, string Value, string Comment)[] Composites =
    [
        ("CardPaddingThickness", "16,12", "卡片内边距：左右 16 / 上下 12"),
        ("CardMarginThickness", "0,0,0,12", "卡片外边距：下方 12"),
        ("NavItemMarginThickness", "4,2", "导航项外边距：左右 4 / 上下 2"),
        ("PageMarginThickness", "28,20,28,0", "页面外边距：左右 28 / 上 20"),
        ("ButtonRowMarginThickness", "0,8,0,0", "按钮行上边距 8"),
        ("ControlPaddingThickness", "12,5", "按钮内边距：左右 12 / 上下 5"),
        ("InputPaddingThickness", "10,4", "输入框 / 下拉内边距：左右 10 / 上下 4"),
        ("ItemPaddingThickness", "10,6", "列表项 / 下拉项内边距：左右 10 / 上下 6"),
        ("InlineGapThickness", "8,0,0,0", "控件与文字的间距 8"),
        ("NavContentMarginThickness", "14,0,10,0", "导航项内容左边距 14 / 右边距 10"),
        ("NavGroupContentMarginThickness", "32,0,10,0", "导航分组内容左边距 32 / 右边距 10"),
        ("NavIndicatorMarginThickness", "2,0,0,0", "导航选中竖条左边距 2"),
        ("NavItemsHostMarginThickness", "12,0,0,0", "导航分组子项缩进 12"),
        ("ExpanderMarginThickness", "4,0,0,0", "导航分组展开按钮左边距 4"),
        ("PopupPaddingThickness", "0,4", "下拉弹层上下内边距 4"),
        ("ItemMarginThickness", "4,1", "下拉项外边距：左右 4 / 上下 1"),
        ("ListItemMarginThickness", "0,1", "列表项上下外边距 1"),
        ("SettingRowGapThickness", "0,0,16,0", "设置行：文字区与控件区的间距 16"),
        ("SettingRowLeadingMarginThickness", "0,0,12,0", "设置行：前置图标 / 徽标与文字区的间距 12"),
        ("SettingRowMetaMarginThickness", "8,0,0,0", "设置行：标题与右侧弱信息（meta）的间距 8"),
        ("EmptyStateMarginThickness", "0,24", "空状态：上下留白 24"),
        ("EmptyStateTitleMarginThickness", "0,8,0,0", "空状态：图标与标题的间距 8"),
        ("EmptyStateDescriptionMarginThickness", "0,4,0,0", "空状态：标题与说明的间距 4"),
        ("TrayMenuSeparatorMarginThickness", "8,4", "托盘菜单分隔线：左右 8 / 上下 4"),
        ("TrayMenuArrowMarginThickness", "8,0,0,0", "托盘菜单子菜单箭头左边距 8"),
        ("TrayMenuIconOpticalMarginThickness", "0,1.5,0,0", "托盘菜单图标列字形的光学对齐补偿：上边距 1.5"
            + "（居中的块被顶下来一半 = 下移 0.75 DIP → 图标墨迹中心与 14px 正文重合；"
            + "实测 96 / 192dpi 一致，残差 ≤ 0.06 DIP）"),
        ("TrayMenuCheckOpticalMarginThickness", "0,1,0,0", "托盘菜单 12px 对勾的光学对齐补偿：上边距 1"
            + "（对勾比 16px 图标矮，墨迹中心天然低 0.25 DIP → 补偿量也小一半）"),
        ("TrayMenuArrowOpticalMarginThickness", "8,1.5,0,0", "托盘菜单子菜单箭头：左边距 8 + 光学对齐上边距 1.5"),
        ("IconOpticalMarginThickness", "0,2.5,0,0", "横向排布里 16px 图标与 14px 文字的光学对齐补偿：上边距 2.5"
            + "（实测：图标墨迹中心原本比文字高 1~2 DIP → 补偿后残差 ≤ 0.5 DIP；"
            + "用于设置窗口导航项与「返回插件列表」按钮）"),
        ("SettingRowMarginThickness", "0,6", "设置行上下外边距 6"),
        ("DescriptionMarginThickness", "0,2,0,0", "说明文字上边距 2"),
        ("PageDescriptionMarginThickness", "0,4,0,0", "页头说明上边距 4"),
        ("ContentGapMarginThickness", "0,16,0,0", "页头与内容区的间距 16"),
        ("SectionGapMarginThickness", "0,12,0,0", "分组之间的间距 12"),
        ("PanelMarginThickness", "0,0,0,8", "面板下方外边距 8"),
        ("ToolbarButtonMarginThickness", "0,0,8,0", "工具条按钮右边距 8"),
        ("ComboArrowMarginThickness", "0,0,10,0", "下拉箭头右边距 10"),
        ("ToggleThumbOffMarginThickness", "3,0,0,0", "开关滑块（关）左边距 3"),
        ("ToggleThumbOnMarginThickness", "0,0,3,0", "开关滑块（开）右边距 3"),
        ("FocusInnerMarginThickness", "2", "焦点环内圈向内收 2（外圈粗细）"),
    ];

    /// <summary>生成 <c>tokens.css</c>（仪表盘只用深色一套）。</summary>
    /// <returns>CSS 文本。</returns>
    public static string TokensCss()
    {
        var sb = new StringBuilder();
        sb.AppendLine("/*");
        sb.AppendLine(" * ScreenMate 设计 token —— **产物，不是源头**（由 tools/theme-gen 生成，请勿手改）。");
        sb.AppendLine(" * 源头：src/ScreenMate.Core/Themes/ThemeTokens.cs；规范：docs/design/40-fluent-design-standard.md。");
        sb.AppendLine(" * 改了源头之后：dotnet run --project tools/theme-gen -- --write");
        sb.AppendLine(" *");
        sb.AppendLine(" * 仪表盘只有深色一套：副屏是「压在壁纸上的玻璃层」，必须对任意壁纸都可读（docs/design/40 §2.5）。");
        sb.AppendLine(" * 强调色（--accent-*）运行时由宿主用系统强调色覆盖（见 dashboard.js 的 applyHostTheme）。");
        sb.AppendLine(" */");
        sb.AppendLine();
        sb.AppendLine(":root {");

        var group = string.Empty;
        foreach (var token in ThemeTokens.Colors)
        {
            AppendGroupComment(sb, ref group, GroupOf(token.Name));
            sb.Append("  --").Append(ThemeNaming.ToCssVariable(token.Name).TrimStart('-')).Append(": ")
                .Append(CssColor(token.Dark)).AppendLine(";");
        }

        foreach (var token in ThemeTokens.Numbers)
        {
            AppendGroupComment(sb, ref group, GroupOf(token.Name));
            sb.Append("  --").Append(ThemeNaming.ToCssVariable(token.Name).TrimStart('-')).Append(": ")
                .Append(Number(token.Value) + token.Unit).AppendLine(";");
        }

        foreach (var token in ThemeTokens.Texts)
        {
            AppendGroupComment(sb, ref group, GroupOf(token.Name));
            sb.Append("  --").Append(ThemeNaming.ToCssVariable(token.Name).TrimStart('-')).Append(": ")
                .Append(token.Value).AppendLine(";");
        }

        sb.AppendLine("}");
        return sb.ToString();
    }

    /// <summary>生成 <c>Tokens.Light.xaml</c> / <c>Tokens.Dark.xaml</c>。</summary>
    /// <param name="variant">变体。</param>
    /// <returns>XAML 文本。</returns>
    public static string TokensXaml(ThemeVariant variant)
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);
        sb.AppendLine("<ResourceDictionary");
        sb.AppendLine("    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
        sb.AppendLine("    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
        sb.AppendLine();

        var group = string.Empty;
        foreach (var token in ThemeTokens.Colors)
        {
            AppendGroupComment(sb, ref group, GroupOf(token.Name), "  ", xml: true);
            var color = variant == ThemeVariant.Light ? token.Light : token.Dark;
            sb.Append("  <SolidColorBrush x:Key=\"").Append(ThemeNaming.ToBrushKey(token.Name))
                .Append("\" Color=\"").Append(color.ToHexArgb()).AppendLine("\" />");
        }

        sb.AppendLine("</ResourceDictionary>");
        return sb.ToString();
    }

    /// <summary>生成 <c>Tokens.HighContrast.xaml</c>（高对比度：颜色全部跟随系统色）。</summary>
    /// <remarks>
    /// 取值来自 <see cref="ThemeHighContrastMap" />（token → 系统色角色），本文件只把角色写成
    /// <c>SystemColors</c> 的资源键引用 —— **不写任何颜色字面量**（高对比度主题由用户选，程序无从得知）。
    /// 画刷用 <c>DynamicResource</c> 引用系统色键：用户在系统里换高对比度主题时颜色跟着变。
    /// </remarks>
    /// <returns>XAML 文本。</returns>
    public static string HighContrastXaml()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);
        sb.AppendLine("<!--");
        sb.AppendLine("  高对比度颜色字典：每个 token 引用一个 SystemColors 资源键（取值由用户在系统里选）。");
        sb.AppendLine("  映射表：src/ScreenMate.Core/Themes/ThemeHighContrast.cs；规范：docs/design/40 §九。");
        sb.AppendLine("-->");
        sb.AppendLine("<ResourceDictionary");
        sb.AppendLine("    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
        sb.AppendLine("    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\">");
        sb.AppendLine();

        var group = string.Empty;
        foreach (var token in ThemeTokens.Colors)
        {
            AppendGroupComment(sb, ref group, GroupOf(token.Name), "  ", xml: true);
            var role = ThemeHighContrastMap.RoleOf(token.Name)
                ?? throw new InvalidOperationException($"颜色 token {token.Name} 没有高对比度角色（见 ThemeHighContrastMap）");

            sb.Append("  <SolidColorBrush x:Key=\"").Append(ThemeNaming.ToBrushKey(token.Name))
                .Append("\" Color=\"{DynamicResource {x:Static SystemColors.").Append(SystemColorKey(role))
                .AppendLine("Key}}\" />");
        }

        sb.AppendLine("</ResourceDictionary>");
        return sb.ToString();
    }

    /// <summary>系统色角色 → <c>SystemColors</c> 的颜色资源键名（只写名字，不引用 WPF 类型）。</summary>
    /// <param name="role">角色。</param>
    /// <returns>资源键名（如 <c>WindowColor</c>）。</returns>
    private static string SystemColorKey(HighContrastRole role) => role switch
    {
        HighContrastRole.Window => "WindowColor",
        HighContrastRole.WindowText => "WindowTextColor",
        HighContrastRole.Control => "ControlColor",
        HighContrastRole.Highlight => "HighlightColor",
        HighContrastRole.HighlightText => "HighlightTextColor",
        HighContrastRole.GrayText => "GrayTextColor",
        _ => throw new ArgumentOutOfRangeException(nameof(role), role, "未登记的系统色角色"),
    };

    /// <summary>生成 <c>Metrics.xaml</c>（与主题无关的度量）。</summary>
    /// <returns>XAML 文本。</returns>
    public static string MetricsXaml()
    {
        var sb = new StringBuilder();
        sb.AppendLine(Header);
        sb.AppendLine("<!--");
        sb.AppendLine("  用法：");
        sb.AppendLine("    圆角   <Border CornerRadius=\"{DynamicResource RadiusMediumCorner}\" …>");
        sb.AppendLine("    间距   <StackPanel Margin=\"{DynamicResource Space16Margin}\" …>   （Margin 是 Thickness，所以额外给了 *Margin）");
        sb.AppendLine("    字号   <TextBlock FontSize=\"{DynamicResource FontSizeBodyValue}\" …>");
        sb.AppendLine("  字重必须用 **FontWeight 类型**的资源（把 Double 丢给 FontWeight → XamlParseException，2026-12-09 真机事故）。");
        sb.AppendLine("-->");
        sb.AppendLine("<ResourceDictionary");
        sb.AppendLine("    xmlns=\"http://schemas.microsoft.com/winfx/2006/xaml/presentation\"");
        sb.AppendLine("    xmlns:x=\"http://schemas.microsoft.com/winfx/2006/xaml\"");
        sb.AppendLine("    xmlns:sys=\"clr-namespace:System;assembly=mscorlib\">");
        sb.AppendLine();

        var group = string.Empty;

        foreach (var token in ThemeTokens.Numbers)
        {
            AppendGroupComment(sb, ref group, GroupOf(token.Name), "  ", xml: true);
            sb.Append("  <sys:Double x:Key=\"").Append(ThemeNaming.ToNumberKey(token.Name)).Append("\">")
                .Append(Number(token.Value)).AppendLine("</sys:Double>");

            if (token.Name.StartsWith("Radius", StringComparison.Ordinal))
            {
                sb.Append("  <CornerRadius x:Key=\"").Append(token.Name).Append("Corner\">")
                    .Append(Number(token.Value)).AppendLine("</CornerRadius>");
            }

            if (token.Name.StartsWith("Space", StringComparison.Ordinal))
            {
                sb.Append("  <Thickness x:Key=\"").Append(token.Name).Append("Margin\">")
                    .Append(Number(token.Value)).AppendLine("</Thickness>");
            }

            if (token.Name.StartsWith("FontWeight", StringComparison.Ordinal))
            {
                sb.Append("  <FontWeight x:Key=\"").Append(token.Name).Append("\">")
                    .Append(token.Name["FontWeight".Length..]).AppendLine("</FontWeight>");
            }

            // 描边宽度还要给 **Thickness** 版本：BorderThickness 是 Thickness 类型，
            // 把 Double 资源丢给它 → 真机 InvalidOperationException（2026-12-10 冒烟抓到）。
            if (token.Name.StartsWith("StrokeWidth", StringComparison.Ordinal)
                || string.Equals(token.Name, "FocusStrokeWidth", StringComparison.Ordinal))
            {
                sb.Append("  <Thickness x:Key=\"").Append(token.Name).Append("Thickness\">")
                    .Append(Number(token.Value)).AppendLine("</Thickness>");
            }
        }

        foreach (var token in ThemeTokens.Texts.Where(t => t.Name.StartsWith("FontFamily", StringComparison.Ordinal)))
        {
            AppendGroupComment(sb, ref group, "字体", "  ", xml: true);
            sb.Append("  <FontFamily x:Key=\"").Append(token.Name).Append("\">")
                .Append(token.Value.Replace(", sans-serif", string.Empty, StringComparison.Ordinal)).AppendLine("</FontFamily>");
        }

        AppendGroupComment(sb, ref group, "组合用 CornerRadius（药丸 / 圆形）", "  ", xml: true);
        foreach (var (key, fromToken, comment) in RadiusComposites)
        {
            var source = ThemeTokens.Numbers.First(n => string.Equals(n.Name, fromToken, StringComparison.Ordinal));
            sb.Append("  <!-- ").Append(comment).Append("（= ").Append(fromToken).Append(' ')
                .Append(Number(source.Value)).Append(" / 2；WPF 不能用 RadiusCircular） -->").AppendLine();
            sb.Append("  <CornerRadius x:Key=\"").Append(key).Append("\">")
                .Append(Number(source.Value / 2)).AppendLine("</CornerRadius>");
        }

        AppendGroupComment(sb, ref group, "组合用 Thickness", "  ", xml: true);
        foreach (var (key, value, comment) in Composites)
        {
            sb.Append("  <!-- ").Append(comment).AppendLine(" -->");
            sb.Append("  <Thickness x:Key=\"").Append(key).Append("\">").Append(value).AppendLine("</Thickness>");
        }

        // 阴影色：DropShadowEffect.Color 要的是 **Color**（给画刷它不收），所以额外产一份 Color 资源。
        var shadow = ThemeTokens.FindColor("Shadow");
        if (shadow is not null)
        {
            AppendGroupComment(sb, ref group, "浮层阴影色（Color：DropShadowEffect 用）", "  ", xml: true);
            sb.Append("  <Color x:Key=\"ShadowColor\">").Append(shadow.Dark.ToHexArgb()).AppendLine("</Color>");
        }

        sb.AppendLine("</ResourceDictionary>");
        return sb.ToString();
    }

    private static string CssColor(ThemeColor color)
        => color.A == 255 ? color.ToHexRgb() : color.ToCssRgba();

    private static string Number(double value)
        => value.ToString(CultureInfo.InvariantCulture);

    private static void AppendGroupComment(StringBuilder sb, ref string current, string next, string indent = "", bool xml = false)
    {
        if (string.Equals(current, next, StringComparison.Ordinal))
        {
            return;
        }

        current = next;

        // XAML 注释里不能出现连续两个连字符，所以两种产物各写各的注释格式。
        if (xml)
        {
            sb.Append(indent).Append("<!-- ").Append(next).AppendLine(" -->");
            return;
        }

        sb.Append(indent).Append("/* ---- ").Append(next).AppendLine(" ---- */");
    }

    private static string GroupOf(string tokenName)
    {
        if (tokenName.StartsWith("Surface", StringComparison.Ordinal) || tokenName.StartsWith("Subtle", StringComparison.Ordinal))
        {
            return "颜色：表面与中性交互态";
        }

        if (tokenName.StartsWith("Text", StringComparison.Ordinal))
        {
            return "颜色：文本";
        }

        if (tokenName.StartsWith("Stroke", StringComparison.Ordinal) && !tokenName.StartsWith("StrokeWidth", StringComparison.Ordinal))
        {
            return "颜色：描边";
        }

        if (tokenName.StartsWith("Accent", StringComparison.Ordinal) || tokenName == "OnAccent" || tokenName == "FocusInner")
        {
            return "颜色：强调（运行时被系统强调色覆盖）";
        }

        if (tokenName.StartsWith("Danger", StringComparison.Ordinal) || tokenName.StartsWith("Success", StringComparison.Ordinal)
            || tokenName.StartsWith("Warning", StringComparison.Ordinal) || tokenName == "Info")
        {
            return "颜色：状态（前景 / 背景 / 描边）";
        }

        if (tokenName.StartsWith("Glass", StringComparison.Ordinal))
        {
            return "颜色：副屏玻璃层";
        }

        if (tokenName.StartsWith("Data", StringComparison.Ordinal))
        {
            return "颜色：副屏数据色板";
        }

        if (tokenName.StartsWith("Radius", StringComparison.Ordinal))
        {
            return "圆角";
        }

        if (tokenName.StartsWith("Space", StringComparison.Ordinal))
        {
            return "间距";
        }

        if (tokenName.StartsWith("FontSize", StringComparison.Ordinal) || tokenName.StartsWith("LineHeight", StringComparison.Ordinal))
        {
            return "字阶";
        }

        if (tokenName.StartsWith("FontWeight", StringComparison.Ordinal))
        {
            return "字重";
        }

        if (tokenName.StartsWith("Duration", StringComparison.Ordinal))
        {
            return "动效时长";
        }

        if (tokenName.StartsWith("Easing", StringComparison.Ordinal))
        {
            return "缓动曲线";
        }

        if (tokenName.StartsWith("Shadow", StringComparison.Ordinal))
        {
            return "阴影（key + ambient 双层）";
        }

        if (tokenName.StartsWith("FontFamily", StringComparison.Ordinal))
        {
            return "字体";
        }

        return "控件 / 导航 / 图标度量";
    }
}
