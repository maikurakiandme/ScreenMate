namespace ScreenMate.Core.Settings;

/// <summary>
/// 生效设置的**唯一写入口**（2026-12-04）。
///
/// <para><b>要解决的问题</b>：<c>AppSettings</c> 是一个被所有组件共享的可变对象，
/// 而此前有 8 处直接「改对象 + <c>SettingsStore.Save</c>」，其中至少两处跑在后台线程
/// （场景调度 <c>System.Threading.Timer</c>、自动接管策略回调）。<c>SettingsStore</c> 的锁
/// 只保证<b>文件不损坏</b>，不保证<b>后写不覆盖前写</b>：后台线程读到的对象可能正被 UI 线程改到一半，
/// 于是「刚在设置里保存的定时规则被静默回滚」这类丢更新迟早发生。</para>
///
/// <para><b>规则</b>：
/// ① 任何对生效设置的修改都必须经由本类（<see cref="Mutate"/> / <see cref="SaveAndCommit"/> / <see cref="Commit"/>）；
/// ② 改对象与写盘在同一把锁里完成 —— 别的写者既看不到改了一半的对象，也插不进两次写之间；
/// ③ <b>写盘失败回滚内存</b>：<see cref="Mutate"/> 先拍快照，<c>Save</c> 抛异常就把快照拷回去，
///    保证「文件里是什么，生效值就是什么」（与设置窗口的写时复制草稿同一条纪律）。
/// </para>
///
/// <para><b>为什么不加「脏标记 + 延迟合并落盘」</b>：合并写会引入「内存已改、文件未写」的窗口，
/// 进程崩溃时丢改动；而设置文件很小（几 KB），每次变更立即落盘的成本可以忽略。</para>
///
/// <para>纯逻辑 + 无 UI 依赖，可单测。</para>
/// </summary>
public sealed class SettingsMutator
{
    private readonly AppSettings _live;
    private readonly SettingsStore _store;
    private readonly object _gate = new();

    /// <param name="live">生效中的设置对象（<b>引用会被长期持有</b>：组合根把它交给了别的组件）。</param>
    /// <param name="store">落盘用的存储。</param>
    public SettingsMutator(AppSettings live, SettingsStore store)
    {
        _live = live ?? throw new ArgumentNullException(nameof(live));
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>生效中的设置对象（只读用途；<b>不要直接改它</b>，改要走本类）。</summary>
    public AppSettings Live => _live;

    /// <summary>
    /// 原子地「改生效设置 + 落盘」。给后台 / 托盘 / 桥回调这类「不是设置窗口保存」的写入用。
    /// </summary>
    /// <remarks>
    /// <paramref name="mutate"/> 里<b>只做字段赋值</b>：它在锁内执行，不要在里面 await、弹窗或回调宿主。
    /// 写盘失败会抛 <see cref="IOException"/>，且生效值已被回滚。
    /// </remarks>
    public void Mutate(Action<AppSettings> mutate)
    {
        ArgumentNullException.ThrowIfNull(mutate);

        lock (_gate)
        {
            var snapshot = AppSettingsClone.Clone(_live);
            try
            {
                mutate(_live);
                _store.Save(_live);
            }
            catch
            {
                // 写盘失败：把生效值恢复成改动前的样子，别让「内存新、文件旧」。
                AppSettingsClone.CopyInto(snapshot, _live);
                throw;
            }
        }
    }

    /// <summary>
    /// 写时复制保存：克隆当前生效值 → 让调用方把改动采集到草稿 → 落盘。
    /// <b>不改生效值</b>（调用方拿草稿去做别的事，之后用 <see cref="Commit"/> 提交）。
    /// </summary>
    /// <returns>保存前的快照与写盘成功的草稿（两个<b>不同</b>的对象，变更判定要用它们比较）。</returns>
    public (AppSettings Before, AppSettings Draft) SaveDraft(Action<AppSettings> capture)
    {
        ArgumentNullException.ThrowIfNull(capture);

        lock (_gate)
        {
            var before = AppSettingsClone.Clone(_live);
            var draft = AppSettingsClone.Clone(before);
            capture(draft);
            _store.Save(draft);
            return (before, draft);
        }
    }

    /// <summary>草稿 → 落盘 → 提交，一条龙（原子）。给「改完就生效、不需要额外副作用」的操作用。</summary>
    public (AppSettings Before, AppSettings Draft) SaveAndCommit(Action<AppSettings> capture)
    {
        ArgumentNullException.ThrowIfNull(capture);

        lock (_gate)
        {
            var before = AppSettingsClone.Clone(_live);
            var draft = AppSettingsClone.Clone(before);
            capture(draft);
            _store.Save(draft);
            AppSettingsClone.CopyInto(draft, _live);
            return (before, draft);
        }
    }

    /// <summary>
    /// 提交一份<b>已经落盘</b>的草稿：把值拷回生效设置（引用不变），不再写盘。
    /// </summary>
    /// <remarks>
    /// 与 <see cref="SaveDraft"/> 之间还有一小段「草稿已落盘、尚未提交」的窗口（设置窗口点保存的那几毫秒），
    /// 这段窗口里如果后台线程改了某个字段，会被草稿覆盖 —— 已知残留边界。
    /// 要彻底消掉：让设置窗口也走 <see cref="SaveAndCommit"/>（草稿 + 落盘 + 提交在同一把锁里）。
    /// </remarks>
    public void Commit(AppSettings draft)
    {
        ArgumentNullException.ThrowIfNull(draft);

        lock (_gate)
        {
            AppSettingsClone.CopyInto(draft, _live);
        }
    }

    /// <summary>一致性读：需要跨字段读出「同一时刻」的值时用（读单个属性直接读 <see cref="Live"/> 即可）。</summary>
    public T Read<T>(Func<AppSettings, T> read)
    {
        ArgumentNullException.ThrowIfNull(read);

        lock (_gate)
        {
            return read(_live);
        }
    }
}
