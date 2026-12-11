using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>
/// 内容预设（场景）：一组内容预设（显示哪些插件 + 壁纸 + 列数），一键切换。
///
/// <para>2026-12-11：从独立的「场景」设置页并进「显示」页 —— 场景本来就是
/// 「副屏上显示什么」的一种预设，单独占一页反而割裂。</para>
/// </summary>
public partial class SceneSection : UserControl
{
    private readonly SettingsContext _context;

    public SceneSection(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        SceneHint.Text = "内容预设 = 一组内容预设（显示哪些插件 + 顺序 + 壁纸 + 列数）。"
            + "把当前设置存成预设后，托盘右键「场景」一键切换。";

        // 空状态：图标 + 标题 + 说明 + 动作（docs/design/40 §七）。
        var createAction = new Button
        {
            Content = "从当前设置创建",
            Style = (Style)FindResource("AccentButtonStyle"),
        };
        createAction.Click += OnCreateScene;
        ScenesEmptyHost.Content = EmptyState.Create(
            "\uE8F1",
            "还没有内容预设",
            "内容预设 = 一组内容预设（显示哪些插件 + 顺序 + 壁纸 + 列数）。填一个名称，把当前设置存成第一个预设。",
            createAction);
    }

    /// <summary>刷新列表（页面切到前台时调一次：预设可能刚在别处被改过）。</summary>
    public void Refresh() => RefreshSceneList();

    private void RefreshSceneList()
    {
        ScenesList.ItemsSource = null;
        ScenesList.ItemsSource = _context.Settings.Scenes;

        // 空列表时卡片不要撑满整页（不然是一大块空白卡片）。
        var empty = _context.Settings.Scenes.Count == 0;
        ScenesEmptyHost.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        UpdateActionStates();
    }

    /// <summary>没选中预设时，「更新 / 重命名 / 删除 / 应用」都不可点（点了也不会有结果）。</summary>
    private void UpdateActionStates()
    {
        var hasSelection = SelectedScene is not null;
        UpdateSceneButton.IsEnabled = hasSelection;
        RenameSceneButton.IsEnabled = hasSelection;
        DeleteSceneButton.IsEnabled = hasSelection;
        ApplySceneButton.IsEnabled = hasSelection;
    }

    private Scene? SelectedScene => ScenesList.SelectedItem as Scene;

    private void OnSceneSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedScene is { } scene)
        {
            SceneNameBox.Text = scene.Name;
        }

        UpdateActionStates();
    }

    private void OnCreateScene(object sender, RoutedEventArgs e)
    {
        var name = SceneNameBox.Text.Trim();
        var validation = Scene.ValidateName(name, _context.Settings.Scenes, null, out var nameError);
        if (validation == Scene.SceneNameValidation.Empty)
        {
            Dialogs.Info(this, nameError!, "内容预设");
            return;
        }

        if (validation == Scene.SceneNameValidation.Duplicate)
        {
            Dialogs.Warn(this, nameError!, "内容预设");
            return;
        }

        // 「当前设置」= 窗口里此刻看到的这组值（含未保存的修改）。
        _context.CaptureAll?.Invoke();
        var scene = Scene.CreateFrom(_context.Settings, name, EnabledPluginIdsInUiOrder());
        // 草稿保存：写盘失败不污染生效中的设置。
        _context.SettingsSaver.SaveAndCommit(_context.Settings, s => s.Scenes.Add(scene));

        RefreshSceneList();
        ScenesList.SelectedItem = scene;
        SceneHint.Text = $"已创建预设「{name}」：{scene.PluginIds.Count} 个插件。";
    }

    private void OnUpdateScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个预设。", "内容预设");
            return;
        }

        _context.CaptureAll?.Invoke();
        scene.UpdateFrom(_context.Settings, EnabledPluginIdsInUiOrder());
        _context.SettingsSaver.SaveAndCommit(_context.Settings, s => s.Scenes.Remove(scene));

        SceneHint.Text = $"预设「{scene.Name}」已更新为当前设置（{scene.PluginIds.Count} 个插件）。";
    }

    private void OnRenameScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个预设。", "内容预设");
            return;
        }

        var name = SceneNameBox.Text.Trim();
        var validation = Scene.ValidateName(name, _context.Settings.Scenes, scene, out var nameError);
        if (validation == Scene.SceneNameValidation.Empty)
        {
            Dialogs.Info(this, nameError!, "内容预设");
            return;
        }

        if (validation == Scene.SceneNameValidation.Duplicate)
        {
            Dialogs.Warn(this, nameError!, "内容预设");
            return;
        }

        // 草稿保存：按 id 找到草稿里对应的那一个改名（草稿是副本，不能改 live 里的对象）。
        _context.SettingsSaver.SaveAndCommit(_context.Settings, s =>
        {
            var target = s.Scenes.FirstOrDefault(x => x.Id == scene.Id);
            if (target is not null)
            {
                target.Name = name;
            }
        });
        RefreshSceneList();
        ScenesList.SelectedItem = scene;
        SceneHint.Text = $"预设已重命名为「{name}」。";
    }

    private void OnDeleteScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个预设。", "内容预设");
            return;
        }

        var answer = Dialogs.Confirm(this, $"确定删除预设「{scene.Name}」？（只是删预设，不影响已装插件和当前设置）", "删除预设");

        if (!answer)
        {
            return;
        }

        _context.SettingsSaver.SaveAndCommit(_context.Settings, s =>
        {
            s.Scenes.Remove(scene);
            if (string.Equals(s.ActiveSceneId, scene.Id, StringComparison.OrdinalIgnoreCase))
            {
                s.ActiveSceneId = string.Empty;
            }
        });
        RefreshSceneList();
        SceneHint.Text = $"已删除预设「{scene.Name}」。";
    }

    private void OnApplyScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个预设。", "内容预设");
            return;
        }

        // 应用 = 预设快照写回设置 → 保存 → 通知组合根生效（壁纸重载 + 清单重写 + 仪表盘重载）。
        // 同样走草稿：写盘失败不污染生效中的设置。
        var installed = _context.PluginService.ListAll().Select(p => p.Id).ToList();
        var before = _context.Settings;
        var draft = _context.SettingsSaver.Save(before, target =>
        {
            scene.ApplyTo(target, installed);
        });
        _context.OnSaved(before, draft);

        SceneHint.Text = $"已应用预设「{scene.Name}」。";
    }

    /// <summary>当前窗口里启用的插件 id（按显示顺序）。</summary>
    private List<string> EnabledPluginIdsInUiOrder()
        => _context.EnabledPluginIds?.Invoke() ?? new List<string>();
}
