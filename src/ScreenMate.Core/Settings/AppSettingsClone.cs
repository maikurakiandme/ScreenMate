using System.Reflection;
using System.Text.Json;

namespace ScreenMate.Core.Settings;

/// <summary>
/// 设置的**深拷贝**（草稿机制的地基）。
///
/// <para><b>为什么需要</b>：设置窗口保存时不能直接改「生效中」的那份设置对象。
/// 改了就等于：写盘失败（磁盘满 / 权限不足）时，内存里的设置已经被改了，
/// 而界面显示的、运行中的又是另一套 —— 状态对不上，用户以为没保存成功，下一次打开设置页
/// 看到的却是新值。</para>
///
/// <para>做法 = <b>写时复制</b>：先把当前设置深拷贝成「草稿」，界面把改动写到草稿上；
/// 写盘成功后才把草稿提交为生效值；失败则草稿丢弃，生效值原封不动。</para>
///
/// <para><b>为什么用 JSON 往返而不是手写字段拷贝</b>：手写拷贝漏掉新加的字段时
/// 是**静默**的 —— 草稿和生效值共享同一个 List，改草稿等于改生效值，回滚机制当场失效。
/// JSON 往返自动覆盖所有字段，新增属性不需要改这里。</para>
/// </summary>
public static class AppSettingsClone
{
    /// <summary>深拷贝一份设置。</summary>
    public static AppSettings Clone(AppSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);

        var json = JsonSerializer.Serialize(source, SettingsJson.Options);
        return JsonSerializer.Deserialize<AppSettings>(json, SettingsJson.Options) ?? new AppSettings();
    }

    /// <summary>
    /// 把一份设置的值**拷贝回**另一个对象（不替换引用）。
    /// </summary>
    /// <remarks>
    /// <para>为什么不能直接 <c>target = Clone(source)</c>：组合根启动时把生效设置的对象**引用**
    /// 交给了别的组件（如 <c>PluginService</c>），换引用会让那些组件手里的对象与生效值分叉。
    /// 拷贝值则保持引用不变，所有持有者自动看到新值。</para>
    ///
    /// <para>实现：先深拷贝一份（保证集合与嵌套对象都不共享引用），
    /// 再把它的属性值逐个搬到目标对象。用反射遍历属性 =
    /// 新增字段自动被覆盖，不会像手写拷贝那样静默漏掉。</para>
    /// </remarks>
    public static void CopyInto(AppSettings source, AppSettings target)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);

        if (ReferenceEquals(source, target))
        {
            return;
        }

        var copy = Clone(source);
        foreach (var property in typeof(AppSettings).GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (!property.CanRead || !property.CanWrite)
            {
                continue;
            }

            property.SetValue(target, property.GetValue(copy));
        }
    }
}
