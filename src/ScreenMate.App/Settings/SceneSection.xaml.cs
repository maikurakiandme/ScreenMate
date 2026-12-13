using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;

namespace ScreenMate.App.Settings;

/// <summary>
/// 内容预设（场景）：一组内容预设（显示哪些插件 + 壁纸 + 列数），一键切换。
///
/// <para>2026-12-11：从独立的「场景」设置页并进「显示」页 —— 场景本来就是
/// 「副屏上显示什么」的一种预设，单独占一页反而割裂。</para>
///
/// <para>2026-12-12 交互重做（用户反馈）：说明与状态分离、起名与保存同排、
/// 每个预设带缩略图、删除/更新/改名一律<b>按 id</b> 操作草稿副本
/// （<see cref="SceneCatalog" />——以前按引用删草稿里的克隆列表，永远删不掉；
/// 「最后一个场景不让删」的真相是<b>所有删除都没生效</b>，只是预设少时更显眼）。</para>
/// </summary>
public partial class SceneSection : UserControl
{
    private readonly SettingsContext _context;

    public SceneSection(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        // 空状态：图标 + 标题 + 说明 + 动作（docs/design/40 §七）。
        var createAction = new Button
        {
            Content = "存为预设",
            Style = (Style)FindResource("AccentButtonStyle"),
        };
        createAction.Click += OnCreateScene;
        ScenesEmptyHost.Content = EmptyState.Create(
            "\uE8F1",
            "还没有内容预设",
            "预设 = 一组显示方式（哪些插件、什么壁纸、几列）。在上面起个名字存一个试试。",
            createAction);
    }

    /// <summary>刷新列表（页面切到前台时调一次：预设可能刚在别处被改过）。</summary>
    public void Refresh() => RefreshSceneList(null);

    /// <summary>列表项：名字 + 摘要 + 缩略图（缩略图是展示件，不进设置）。</summary>
    private sealed class SceneListItem
    {
        public SceneListItem(string id, string name, string meta, FrameworkElement thumbnail)
        {
            Id = id;
            Name = name;
            Meta = meta;
            Thumbnail = thumbnail;
        }

        public string Id { get; }

        public string Name { get; }

        public string Meta { get; }

        public FrameworkElement Thumbnail { get; }
    }

    private void RefreshSceneList(string? selectId)
    {
        ScenesList.ItemsSource = null;
        ScenesList.ItemsSource = _context.Settings.Scenes
            .Select(ToListItem)
            .ToList();

        // 空列表时卡片不要撑满整页（不然是一大块空白卡片）。
        var empty = _context.Settings.Scenes.Count == 0;
        ScenesEmptyHost.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;

        if (selectId is not null)
        {
            ScenesList.SelectedItem = ((IEnumerable<SceneListItem>)ScenesList.ItemsSource)
                .FirstOrDefault(i => string.Equals(i.Id, selectId, StringComparison.OrdinalIgnoreCase));
        }

        UpdateActionStates();
    }

    /// <summary>场景 → 列表项（摘要一行 + 缩略图）。</summary>
    private SceneListItem ToListItem(Scene scene)
    {
        var plugins = scene.PluginIds.Count;
        var wallpaper = string.IsNullOrWhiteSpace(scene.WallpaperPath)
            ? "无壁纸"
            : Path.GetFileName(scene.WallpaperPath.TrimEnd('/', '\\'));
        var columns = scene.DashboardColumns > 0 ? $"{scene.DashboardColumns} 列" : "自动列";
        var meta = $"{plugins} 个插件 · {wallpaper} · {columns}";

        return new SceneListItem(scene.Id, scene.Name, meta, MakeSceneThumbnail(scene));
    }

    /// <summary>
    /// 场景缩略图：小「屏幕」里铺壁纸缩略（有图片文件时）+ 按列数摆插件格子。
    /// 纯展示，不参与保存；壁纸解码到 2 倍缩略宽度，不吃内存。
    /// </summary>
    private static FrameworkElement MakeSceneThumbnail(Scene scene)
    {
        // 56×32（官方间距 ramp 上的值），与「卡片位置」缩略图同一套视觉语言。
        const double thumbWidth = 56;
        const double thumbHeight = 32;

        var screen = new Border
        {
            Width = thumbWidth,
            Height = thumbHeight,
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
        };
        screen.SetResourceReference(Border.BackgroundProperty, "SurfaceSecondaryBrush");
        screen.SetResourceReference(Border.BorderBrushProperty, "StrokeDefaultBrush");
        screen.SetResourceReference(Border.CornerRadiusProperty, "RadiusSmallCorner");

        var grid = new Grid();

        var wallpaper = TryLoadWallpaper(scene.WallpaperPath);
        if (wallpaper is not null)
        {
            grid.Children.Add(new Image
            {
                Source = wallpaper,
                Stretch = Stretch.UniformToFill,
            });
        }

        // 插件格子：一眼看出「摆了几个卡片、几列」。最多画 8 个（再多缩略图里也数不清）。
        var tiles = Math.Min(Math.Max(scene.PluginIds.Count, 0), 8);
        if (tiles > 0)
        {
            var columns = scene.DashboardColumns > 0
                ? Math.Min(scene.DashboardColumns, 4)
                : Math.Min(tiles, 2);
            var rows = (tiles + columns - 1) / columns;

            var panel = new UniformGrid
            {
                Columns = columns,
                Rows = rows,
                Margin = new Thickness(4),
            };
            for (var i = 0; i < tiles; i++)
            {
                var tile = new Border { Margin = new Thickness(1) };
                tile.SetResourceReference(Border.BackgroundProperty, "AccentSubtleBrush");
                tile.SetResourceReference(Border.CornerRadiusProperty, "RadiusSmallCorner");
                panel.Children.Add(tile);
            }

            grid.Children.Add(panel);
        }

        screen.Child = grid;
        return screen;
    }

    /// <summary>壁纸路径是图片文件才解码成缩略（目录 / 视频 / 不存在 → null，缩略图只留格子）。</summary>
    private static ImageSource? TryLoadWallpaper(string? path)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                return null;
            }

            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".jpg" or ".jpeg" or ".png" or ".bmp" or ".gif" or ".webp" or ".tif" or ".tiff"))
            {
                return null;
            }

            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.DecodePixelWidth = 112; // 2 倍缩略宽度；OnLoad 释放文件锁
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }
        catch (Exception)
        {
            // 壁纸文件损坏 / 无权限：缩略图退化成「只有格子」，不影响任何功能。
            return null;
        }
    }

    /// <summary>没选中预设时，「应用 / 更新 / 重命名 / 删除」都不可点（点了也不会有结果）。</summary>
    private void UpdateActionStates()
    {
        var hasSelection = SelectedSceneId is not null;
        UpdateSceneButton.IsEnabled = hasSelection;
        RenameSceneButton.IsEnabled = hasSelection;
        DeleteSceneButton.IsEnabled = hasSelection;
        ApplySceneButton.IsEnabled = hasSelection;
    }

    private string? SelectedSceneId => (ScenesList.SelectedItem as SceneListItem)?.Id;

    private Scene? SelectedScene =>
        SelectedSceneId is { } id ? SceneCatalog.FindById(_context.Settings.Scenes, id) : null;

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
            // 不弹窗打断：状态行提示 + 焦点回到输入框（名字就在按钮旁边，因果一眼可见）。
            SceneStatus.Text = "先给预设起个名字。";
            SceneNameBox.Focus();
            return;
        }

        if (validation == Scene.SceneNameValidation.Duplicate)
        {
            SceneStatus.Text = nameError!;
            SceneNameBox.Focus();
            return;
        }

        // 「当前设置」= 窗口里此刻看到的这组值（含未保存的修改）。
        _context.CaptureAll?.Invoke();
        var scene = Scene.CreateFrom(_context.Settings, name, EnabledPluginIdsInUiOrder());

        // 草稿保存：写盘失败不污染生效中的设置。
        _context.SettingsSaver.SaveAndCommit(_context.Settings, s => s.Scenes.Add(scene));

        // SaveAndCommit 会把草稿的 Scenes 整体拷回生效设置（对象已换新）→ 回选按 id。
        RefreshSceneList(scene.Id);
        SceneStatus.Text = $"已存为预设「{name}」。";
    }

    private void OnUpdateScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            SceneStatus.Text = "先在列表里选一个预设。";
            return;
        }

        _context.CaptureAll?.Invoke();
        var pluginIds = EnabledPluginIdsInUiOrder();

        // 按 id 更新**草稿里的副本**（不能改 live 对象：写时复制，见 SceneCatalog 注释）。
        _context.SettingsSaver.SaveAndCommit(
            _context.Settings,
            s => SceneCatalog.UpdateById(s.Scenes, scene.Id, s, pluginIds));

        RefreshSceneList(scene.Id);
        SceneStatus.Text = $"预设「{scene.Name}」已更新为当前设置。";
    }

    private void OnRenameScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            SceneStatus.Text = "先在列表里选一个预设。";
            return;
        }

        var name = SceneNameBox.Text.Trim();
        var validation = Scene.ValidateName(name, _context.Settings.Scenes, scene, out var nameError);
        if (validation == Scene.SceneNameValidation.Empty)
        {
            SceneStatus.Text = "填个新名字再点「重命名」。";
            SceneNameBox.Focus();
            return;
        }

        if (validation == Scene.SceneNameValidation.Duplicate)
        {
            SceneStatus.Text = nameError!;
            SceneNameBox.Focus();
            return;
        }

        _context.SettingsSaver.SaveAndCommit(
            _context.Settings,
            s => SceneCatalog.RenameById(s.Scenes, scene.Id, name));

        RefreshSceneList(scene.Id);
        SceneStatus.Text = $"预设已改名为「{name}」。";
    }

    private void OnDeleteScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            SceneStatus.Text = "先在列表里选一个预设。";
            return;
        }

        var answer = Dialogs.Confirm(this, $"确定删除预设「{scene.Name}」？（只是删预设，不影响已装插件和当前设置）", "删除预设");

        if (!answer)
        {
            return;
        }

        _context.SettingsSaver.SaveAndCommit(_context.Settings, s =>
        {
            SceneCatalog.RemoveById(s.Scenes, scene.Id);
            if (string.Equals(s.ActiveSceneId, scene.Id, StringComparison.OrdinalIgnoreCase))
            {
                s.ActiveSceneId = string.Empty;
            }
        });

        RefreshSceneList(null);
        SceneNameBox.Text = string.Empty;
        SceneStatus.Text = $"已删除预设「{scene.Name}」。";
    }

    private void OnApplyScene(object sender, RoutedEventArgs e)
    {
        if (SelectedScene is not { } scene)
        {
            SceneStatus.Text = "先在列表里选一个预设。";
            return;
        }

        // 应用 = 预设快照写回设置 → 保存 → 通知组合根生效（壁纸重载 + 清单重写 + 仪表盘重载）。
        // 同样走草稿：写盘失败不污染生效中的设置。
        var installed = _context.PluginService.ListAll().Select(p => p.Id).ToList();
        var before = _context.Settings;
        var draft = _context.SettingsSaver.Save(before, target =>
        {
            var snapshot = SceneCatalog.FindById(before.Scenes, scene.Id) ?? scene;
            snapshot.ApplyTo(target, installed);
        });
        _context.OnSaved(before, draft);

        RefreshSceneList(scene.Id);
        SceneStatus.Text = $"已应用预设「{scene.Name}」。";
    }

    /// <summary>当前窗口里启用的插件 id（按显示顺序）。</summary>
    private List<string> EnabledPluginIdsInUiOrder()
        => _context.EnabledPluginIds?.Invoke() ?? new List<string>();
}
