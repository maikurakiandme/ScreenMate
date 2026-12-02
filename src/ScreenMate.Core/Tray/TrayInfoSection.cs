namespace ScreenMate.Core.Tray;

/// <summary>
/// 托盘信息区的一个分区 = 一个来源的一块内容（MiniMax / MiMo / 天气 …）。
///
/// <para>分区是「宿主统一排版」的最小单位：宿主按分区分组渲染，品牌色、图标、备注都挂在分区上，
/// 插件不直接控制像素（AGENTS.md：App 层不写可测逻辑，排版归宿主）。</para>
/// </summary>
/// <param name="SourceId">来源 id（插件 id；宿主内置来源用保留 id）。</param>
/// <param name="SectionId">分区 id（同一来源内唯一；重复发布时整块替换）。</param>
/// <param name="Title">分区标题（厂商名 / "天气"）。</param>
/// <param name="Entries">条目列表（至少一条）。</param>
/// <param name="Icon">图标文字（emoji）；null = 不显示。</param>
/// <param name="Accent">品牌色 #RRGGBB（圆点 + 进度条）；null = 用宿主默认色。</param>
/// <param name="AccentTo">渐变终点 #RRGGBB（可选；null = 纯色）。</param>
/// <param name="Note">备注（"旧数据 12:34" 之类）；null = 不显示。</param>
/// <param name="Error">错误提示（取数失败等）；null = 无。</param>
/// <param name="Low">整个分区都是低额度（整块淡红底）。</param>
public sealed record TrayInfoSection(
    string SourceId,
    string SectionId,
    string Title,
    IReadOnlyList<TrayInfoEntry> Entries,
    string? Icon = null,
    string? Accent = null,
    string? AccentTo = null,
    string? Note = null,
    bool Low = false,
    string? Error = null)
{
    /// <summary>分区在信息区里的唯一键（来源 + 分区）。</summary>
    public string Key => $"{SourceId}/{SectionId}";
}
