using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>场景：一组内容预设（显示哪些插件 + 壁纸 + 列数），一键切换。</summary>
public partial class ScenesPage : UserControl, ISettingsPage
{
    private readonly SettingsContext _context;

    public ScenesPage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        SceneHint.Text = "场景 = 一组内容预设（显示哪些插件 + 顺序 + 壁纸 + 列数）。"
            + "把当前设置存成场景后，托盘右键「场景」一键切换；「应用此场景」会保存并关闭设置窗口。";
    }

    public string Title => "场景";

    public void Load(AppSettings settings)
    {
        RefreshSceneList();
    }

    public void Capture(AppSettings settings)
    {
        // 场景的增删改当场生效（各自点按钮时就落盘），这里不参与统一保存。
    }

    public void OnShown()
    {
        RefreshSceneList();
    }

    private void RefreshSceneList()
    {
        ScenesList.ItemsSource = null;
        ScenesList.ItemsSource = _context.Settings.Scenes;
    }

    private Scene? SelectedScene => ScenesList.SelectedItem as Scene;

    private void OnSceneSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SelectedScene is { } scene)
        {
            SceneNameBox.Text = scene.Name;
        }
    }

    private void OnCreateScene(object sender, RoutedEventArgs e)
    {
        var name = SceneNameBox.Text.Trim();
        var validation = Scene.ValidateName(name, _context.Settings.Scenes, null, out var nameError);
        if (validation == Scene.SceneNameValidation.Empty)
        {
            Dialogs.Info(this, nameError!, "场景");
            return;
        }

        if (validation == Scene.SceneNameValidation.Duplicate)
        {
            Dialogs.Warn(this, nameError!, "场景");
            return;
        }

        // 「当前设置」= 窗口里此刻看到的这组值（含未保存的修改）。
        _context.CaptureAll?.Invoke();
        var scene = Scene.CreateFrom(_context.Settings, name, EnabledPluginIdsInUiOrder());
        _context.Settings.Scenes.Add(scene);
        _context.Store.Save(_context.Settings);

        RefreshSceneList();
        ScenesList.SelectedItem = scene;
        SceneHint.Text = $"已创建场景「{name}」：{scene.PluginIds.Count} 个插件。";
    }

    private void OnUpdateScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个场景。", "场景");
            return;
        }

        _context.CaptureAll?.Invoke();
        scene.UpdateFrom(_context.Settings, EnabledPluginIdsInUiOrder());
        _context.Store.Save(_context.Settings);

        SceneHint.Text = $"场景「{scene.Name}」已更新为当前设置（{scene.PluginIds.Count} 个插件）。";
    }

    private void OnRenameScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个场景。", "场景");
            return;
        }

        var name = SceneNameBox.Text.Trim();
        var validation = Scene.ValidateName(name, _context.Settings.Scenes, scene, out var nameError);
        if (validation == Scene.SceneNameValidation.Empty)
        {
            Dialogs.Info(this, nameError!, "场景");
            return;
        }

        if (validation == Scene.SceneNameValidation.Duplicate)
        {
            Dialogs.Warn(this, nameError!, "场景");
            return;
        }

        scene.Name = name;
        _context.Store.Save(_context.Settings);
        RefreshSceneList();
        ScenesList.SelectedItem = scene;
        SceneHint.Text = $"场景已重命名为「{name}」。";
    }

    private void OnDeleteScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个场景。", "场景");
            return;
        }

        var answer = Dialogs.Confirm(this, $"确定删除场景「{scene.Name}」？（只是删预设，不影响已装插件和当前设置）", "删除场景");

        if (!answer)
        {
            return;
        }

        _context.Settings.Scenes.Remove(scene);
        if (string.Equals(_context.Settings.ActiveSceneId, scene.Id, StringComparison.OrdinalIgnoreCase))
        {
            _context.Settings.ActiveSceneId = string.Empty;
        }

        _context.Store.Save(_context.Settings);
        RefreshSceneList();
        SceneHint.Text = $"已删除场景「{scene.Name}」。";
    }

    private void OnApplyScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            Dialogs.Info(this, "先在列表里选一个场景。", "场景");
            return;
        }

        // 应用 = 场景快照写回设置 → 保存 → 通知组合根生效（壁纸重载 + 清单重写 + 仪表盘重载）。
        var installed = _context.PluginService.ListAll().Select(p => p.Id).ToList();
        scene.ApplyTo(_context.Settings, installed);
        _context.Store.Save(_context.Settings);
        _context.OnSaved(_context.Settings);

        _context.CloseWindow?.Invoke();
    }

    /// <summary>当前窗口里启用的插件 id（按显示顺序）。</summary>
    private List<string> EnabledPluginIdsInUiOrder()
        => _context.EnabledPluginIds?.Invoke() ?? new List<string>();
}
