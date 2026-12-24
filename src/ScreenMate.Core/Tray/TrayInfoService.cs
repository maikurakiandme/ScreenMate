using System.Globalization;

namespace ScreenMate.Core.Tray;

/// <summary>
/// 托盘信息区的注册表：谁（插件 / 宿主内置来源）发布了什么内容。
///
/// <para><b>为什么在 Core</b>：信息区是宿主的能力（docs/archive/25），
/// 「发布 / 替换 / 清除 / 快照」是可测的纯逻辑，App 层只负责把它画出来。</para>
///
/// <para><b>替换语义</b>：一次 <see cref="Publish"/> 提交的是某个来源的<b>全量</b>分区
/// → 该来源旧分区被整体替换。这样「某个 provider 的密钥被删了」「某条数据过期了」
/// 都能自然消失，不会留下上次的残影。</para>
///
/// <para><b>线程安全</b>：写入方有两个（宿主取数线程、插件桥调用所在的 UI 线程）→ 内部加锁。</para>
/// </summary>
public sealed class TrayInfoService
{
    private readonly object _gate = new();

    /// <summary>来源 id → 该来源的分区（保持发布顺序）。</summary>
    private readonly Dictionary<string, List<TrayInfoSection>> _bySource = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>来源 id → 上次内容的指纹（内容没变就不发事件，避免无谓的 UI 重建）。</summary>
    private readonly Dictionary<string, string> _signatures = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>来源的显示顺序（按首次发布先后）。</summary>
    private readonly List<string> _sourceOrder = new();

    /// <summary>内容变了（发布 / 清除）→ 宿主刷新浮窗。</summary>
    public event Action? Changed;

    /// <summary>
    /// 发布一个来源的全部分区（替换该来源已有的分区）。
    /// 空列表 = 清空该来源（与 <see cref="Clear"/> 等价）。
    /// </summary>
    /// <returns>内容是否变了（没变则不触发 <see cref="Changed"/>）。</returns>
    public bool Publish(string sourceId, IReadOnlyList<TrayInfoSection> sections)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
        {
            return false;
        }

        var signature = Signature(sections);
        bool changed;

        lock (_gate)
        {
            if (sections.Count == 0)
            {
                changed = RemoveSource(sourceId);
            }
            else
            {
                if (!_bySource.ContainsKey(sourceId))
                {
                    _sourceOrder.Add(sourceId);
                }

                _bySource[sourceId] = sections.ToList();
                changed = !_signatures.TryGetValue(sourceId, out var previous) || previous != signature;
                _signatures[sourceId] = signature;
            }
        }

        // 内容没变就不通知（插件每秒发布一次也不该每秒重建 UI）。
        if (changed)
        {
            Changed?.Invoke();
        }

        return changed;
    }

    /// <summary>清空某个来源的全部分区（插件卸载 / 关闭时用）。</summary>
    public void Clear(string sourceId)
    {
        if (string.IsNullOrWhiteSpace(sourceId))
        {
            return;
        }

        lock (_gate)
        {
            if (!RemoveSource(sourceId))
            {
                return;
            }
        }

        Changed?.Invoke();
    }

    /// <summary>当前信息区的全部分区（按来源顺序、来源内按发布顺序）。</summary>
    public IReadOnlyList<TrayInfoSection> Snapshot()
    {
        lock (_gate)
        {
            var result = new List<TrayInfoSection>();
            foreach (var sourceId in _sourceOrder)
            {
                if (_bySource.TryGetValue(sourceId, out var sections))
                {
                    result.AddRange(sections);
                }
            }

            return result;
        }
    }

    /// <summary>当前是否有任何内容（没有就别弹浮窗）。</summary>
    public bool HasContent => Snapshot().Count > 0;

    /// <summary>清空全部（退出 / 场景切换时用）。</summary>
    public void ClearAll()
    {
        lock (_gate)
        {
            if (_bySource.Count == 0)
            {
                return;
            }

            _bySource.Clear();
            _sourceOrder.Clear();
        }

        Changed?.Invoke();
    }

    /// <summary>移除一个来源（调用方需持锁）。</summary>
    private bool RemoveSource(string sourceId)
    {
        _signatures.Remove(sourceId);

        if (!_bySource.Remove(sourceId))
        {
            return false;
        }

        _sourceOrder.RemoveAll(id => string.Equals(id, sourceId, StringComparison.OrdinalIgnoreCase));
        return true;
    }

    /// <summary>
    /// 内容的指纹（用于判断「变了没」）。
    /// 手写而不是用 record 相等：<c>IReadOnlyList</c> 的相等是引用相等，比不出来。
    /// </summary>
    private static string Signature(IReadOnlyList<TrayInfoSection> sections)
    {
        var parts = new List<string>(sections.Count);

        foreach (var section in sections)
        {
            var head = string.Join(
                "|",
                section.SectionId,
                section.Title,
                section.Icon ?? string.Empty,
                section.Accent ?? string.Empty,
                section.AccentTo ?? string.Empty,
                section.Note ?? string.Empty,
                section.Error ?? string.Empty,
                section.Low ? "1" : "0");

            foreach (var entry in section.Entries)
            {
                head += ";" + string.Join(
                    "|",
                    entry.Label,
                    entry.Percent?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty,
                    entry.Text ?? string.Empty,
                    entry.Low ? "1" : "0",
                    entry.ElapsedPercent?.ToString("0.###", CultureInfo.InvariantCulture) ?? string.Empty);
            }

            parts.Add(head);
        }

        return string.Join("##", parts);
    }
}
