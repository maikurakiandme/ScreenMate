namespace ScreenMate.Core.Settings;

/// <summary>
/// 「写时复制」保存：界面改动先写到**草稿**，写盘成功后才提交为生效值。
///
/// <para><b>要解决的两个问题</b>（都在 App 层看不出来，只能靠这里的规则挡住）：</para>
/// <list type="number">
/// <item>写盘失败（磁盘满 / 权限不足）时，<b>生效中的设置不会被污染</b>——
/// 改动只落在草稿上，失败即丢弃。</item>
/// <item>调用方能拿到「保存前」与「保存后」<b>两个不同的对象</b>，
/// 从而正确算出「改了什么」（如换副屏要重启接管）。
/// 以前是在 App 层内联比较两个引用，而保存时传进去的往往是<b>同一个对象</b>，
/// 比较恒为 false → 判定静默失效（真机 bug：换副屏后接管不迁移）。</item>
/// </list>
///
/// <para>纯逻辑 + 无 UI 依赖，可单测。</para>
/// </summary>
public sealed class SettingsSaveService
{
    private readonly SettingsStore _store;

    public SettingsSaveService(SettingsStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
    }

    /// <summary>
    /// 保存一次设置改动。
    /// </summary>
    /// <param name="current">当前生效中的设置（<strong>不会被本方法修改</strong>）。</param>
    /// <param name="capture">把界面上的改动采集到给定对象（草稿）里。</param>
    /// <returns>写盘成功的草稿（= 保存后的设置）。</returns>
    /// <exception cref="IOException">写盘失败（此时 <paramref name="current" /> 未被改动）。</exception>
    public AppSettings Save(AppSettings current, Action<AppSettings> capture)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(capture);

        var draft = AppSettingsClone.Clone(current);
        capture(draft);
        _store.Save(draft);
        return draft;
    }

    /// <summary>
    /// 保存并**提交**：写盘成功后把草稿的值拷回生效设置（引用不变）。
    /// </summary>
    /// <remarks>
    /// 用于「改了就立刻生效、但不需要触发其它副作用」的操作
    /// （新增/重命名/删除场景、增删定时规则）。
    /// 需要副作用的（换壁纸、改列数、换副屏）走组合根的 OnSaved。
    /// </remarks>
    public AppSettings SaveAndCommit(AppSettings current, Action<AppSettings> capture)
    {
        var draft = Save(current, capture);
        AppSettingsClone.CopyInto(draft, current);
        return draft;
    }
}
