using ScreenMate.Core.Settings;

namespace ScreenMate.App.Settings;

/// <summary>
/// 设置窗口的一个页面。
/// 页面自己负责「读进来」（<see cref="Load" />）与「写回去」（<see cref="Capture" />），
/// 设置窗口只管导航与保存按钮（见 docs/design/13-cursor-boundary-and-layout.md）。
/// </summary>
public interface ISettingsPage
{
    /// <summary>页面标题（显示在内容区顶部）。</summary>
    string Title { get; }

    /// <summary>页面一句话说明（显示在标题下方；没有就留空）。</summary>
    string? Description => null;

    /// <summary>把设置读进界面（页面第一次创建时调用）。</summary>
    void Load(AppSettings settings);

    /// <summary>把界面上的值写回设置（点「保存」时对所有已创建页面调用）。</summary>
    void Capture(AppSettings settings);

    /// <summary>每次被切到前台时调用（多页面共享的状态在这里同步）。</summary>
    void OnShown();
}

/// <summary>
/// 插件在设置界面里的共享状态。
/// 插件总览页与插件独立设置页都要显示/修改「启用、顺序」，共用一份状态才不会两边打架。
/// </summary>
public sealed class PluginEntryState
{
    public required Plugins.PluginDescriptor Descriptor { get; init; }

    /// <summary>是否启用（未启用的插件不在副屏显示）。</summary>
    public bool Enabled { get; set; } = true;
}
