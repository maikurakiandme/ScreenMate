using System.Globalization;
using System.Text.Json;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 解析插件通过 <c>tray.publish</c> 提交的内容（docs/archive/25 通道 B）。
///
/// <para><b>为什么要宿主强制校验</b>：插件是 Web 模块、身份不可信（docs/research/00 R8）。
/// 信息区是宿主的地盘，插件不能塞爆它、不能塞超长文本、不能塞非法颜色。
/// 超限就<b>截断</b>（能显示就显示），格式错就<b>整条拒绝</b>并回报错误。</para>
///
/// <para>payload 形如：
/// <code>
/// { "sections": [ { "id": "weather", "title": "天气", "accent": "#4C8DFF",
///                    "entries": [ { "label": "北京", "percent": 62, "text": "26° 多云",
///                                   "elapsedPercent": 40 } ] } ] }
/// </code>
/// </para>
/// </summary>
public static class TrayInfoParser
{
    /// <summary>一次发布最多几个分区。</summary>
    public const int MaxSections = 8;

    /// <summary>一个分区最多几条条目。</summary>
    public const int MaxEntriesPerSection = 20;

    /// <summary>分区 id 最长长度。</summary>
    public const int MaxSectionIdLength = 32;

    /// <summary>标题最长长度。</summary>
    public const int MaxTitleLength = 64;

    /// <summary>条目标签最长长度。</summary>
    public const int MaxLabelLength = 32;

    /// <summary>右侧文本最长长度。</summary>
    public const int MaxTextLength = 64;

    /// <summary>备注最长长度。</summary>
    public const int MaxNoteLength = 64;

    /// <summary>
    /// 解析 payload。成功返回 true + 分区列表；失败返回 false + 错误文案（可直接回给插件）。
    /// </summary>
    /// <param name="payload">桥调用参数（{ sections: [...] }）。</param>
    /// <param name="sourceId">来源 id（由宿主按桥调用身份确定，**不取自 payload**）。</param>
    /// <param name="sections">解析出的分区。</param>
    /// <param name="error">失败原因。</param>
    public static bool TryParse(
        JsonElement payload,
        string sourceId,
        out IReadOnlyList<TrayInfoSection> sections,
        out string? error)
    {
        sections = Array.Empty<TrayInfoSection>();
        error = null;

        if (string.IsNullOrWhiteSpace(sourceId))
        {
            error = "缺少插件身份。";
            return false;
        }

        if (!payload.TryGetProperty("sections", out var sectionsEl) || sectionsEl.ValueKind != JsonValueKind.Array)
        {
            error = "sections 必须是数组。";
            return false;
        }

        if (sectionsEl.GetArrayLength() == 0)
        {
            error = "sections 不能为空（要清空请调用 tray.clear）。";
            return false;
        }

        if (sectionsEl.GetArrayLength() > MaxSections)
        {
            error = $"一次最多发布 {MaxSections} 个分区。";
            return false;
        }

        var result = new List<TrayInfoSection>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var sectionEl in sectionsEl.EnumerateArray())
        {
            if (sectionEl.ValueKind != JsonValueKind.Object)
            {
                error = "分区必须是对象。";
                return false;
            }

            var id = ReadString(sectionEl, "id");
            if (string.IsNullOrWhiteSpace(id))
            {
                error = "分区缺少 id。";
                return false;
            }

            id = Truncate(id, MaxSectionIdLength);
            if (!seen.Add(id))
            {
                error = $"分区 id 重复：{id}。";
                return false;
            }

            var title = Truncate(ReadString(sectionEl, "title") ?? id, MaxTitleLength);

            if (!sectionEl.TryGetProperty("entries", out var entriesEl) || entriesEl.ValueKind != JsonValueKind.Array)
            {
                error = $"分区 {id} 缺少 entries。";
                return false;
            }

            if (entriesEl.GetArrayLength() == 0)
            {
                error = $"分区 {id} 没有条目。";
                return false;
            }

            if (entriesEl.GetArrayLength() > MaxEntriesPerSection)
            {
                error = $"分区 {id} 最多 {MaxEntriesPerSection} 条条目。";
                return false;
            }

            var entries = new List<TrayInfoEntry>();
            foreach (var entryEl in entriesEl.EnumerateArray())
            {
                if (entryEl.ValueKind != JsonValueKind.Object)
                {
                    error = $"分区 {id} 的条目必须是对象。";
                    return false;
                }

                var label = Truncate(ReadString(entryEl, "label") ?? string.Empty, MaxLabelLength);

                double? percent = null;
                if (entryEl.TryGetProperty("percent", out var percentEl)
                    && percentEl.ValueKind == JsonValueKind.Number
                    && percentEl.TryGetDouble(out var rawPercent))
                {
                    percent = Math.Clamp(rawPercent, 0, 100);
                }

                var text = ReadString(entryEl, "text");
                text = text is null ? null : Truncate(text, MaxTextLength);

                var low = entryEl.TryGetProperty("low", out var lowEl)
                    && lowEl.ValueKind == JsonValueKind.True;

                // 周期时间进度（可选，0..100）：托盘条形里用它插一个 `|` 标出时间进展。
                double? elapsedPercent = null;
                if (entryEl.TryGetProperty("elapsedPercent", out var elapsedEl)
                    && elapsedEl.ValueKind == JsonValueKind.Number
                    && elapsedEl.TryGetDouble(out var rawElapsed))
                {
                    elapsedPercent = Math.Clamp(rawElapsed, 0, 100);
                }

                entries.Add(new TrayInfoEntry(label, percent, text, low, elapsedPercent));
            }

            var accent = ReadAccent(sectionEl, "accent");
            var accentTo = ReadAccent(sectionEl, "accentTo");
            var note = ReadString(sectionEl, "note");
            var icon = ReadString(sectionEl, "icon");
            var lowSection = sectionEl.TryGetProperty("low", out var lowEl2)
                && lowEl2.ValueKind == JsonValueKind.True;

            result.Add(new TrayInfoSection(
                sourceId,
                id,
                title,
                entries,
                icon is null ? null : Truncate(icon, 8),
                accent,
                accentTo,
                note is null ? null : Truncate(note, MaxNoteLength),
                lowSection));
        }

        sections = result;
        return true;
    }

    /// <summary>读一个 #RRGGBB 颜色字段；格式不对就当没有（回落到默认色），不整条拒绝。</summary>
    private static string? ReadAccent(JsonElement element, string name)
    {
        var value = ReadString(element, name);
        return TrayProviderTheme.IsValidHex(value) ? value!.Trim().ToUpperInvariant() : null;
    }

    private static string? ReadString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value))
        {
            return null;
        }

        return value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetDouble().ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
    }

    private static string Truncate(string text, int max) =>
        text.Length <= max ? text : text[..max];
}
