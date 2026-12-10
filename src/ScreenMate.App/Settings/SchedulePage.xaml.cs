using System.Windows;
using System.Windows.Controls;
using ScreenMate.Core.Settings;
using UserControl = System.Windows.Controls.UserControl;
using CheckBox = System.Windows.Controls.CheckBox;

namespace ScreenMate.App.Settings;

/// <summary>场景定时：到点自动切换场景。</summary>
public partial class SchedulePage : UserControl, ISettingsPage
{
    private static readonly DayOfWeek[] DayOrder =
    {
        DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday,
        DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday,
    };

    private readonly SettingsContext _context;

    public SchedulePage(SettingsContext context)
    {
        InitializeComponent();
        _context = context;

        ScheduleHint.Text = "到点自动切换场景（如 09:00 工作、18:00 休息）。"
            + "改动保存后立即生效；手动切换的场景在下一个规则时间点前保持有效（不会被抢回）。";
    }

    public string Title => "定时";

    /// <inheritdoc />
    public string? Description => "到点自动切换场景（如 09:00 工作、18:00 休息）。";

    public void Load(AppSettings settings)
    {
        RefreshScheduleList();
    }

    public void Capture(AppSettings settings)
    {
        // 定时规则当场生效（增删改时直接落盘）。
    }

    public void OnShown()
    {
        RefreshScheduleList();
    }

    private CheckBox[] DayBoxes => new[] { DayBoxMon, DayBoxTue, DayBoxWed, DayBoxThu, DayBoxFri, DayBoxSat, DayBoxSun };

    private static string DayLabel(DayOfWeek day) => day switch
    {
        DayOfWeek.Monday => "周一",
        DayOfWeek.Tuesday => "周二",
        DayOfWeek.Wednesday => "周三",
        DayOfWeek.Thursday => "周四",
        DayOfWeek.Friday => "周五",
        DayOfWeek.Saturday => "周六",
        _ => "周日",
    };

    private void RefreshScheduleList()
    {
        SchedulesList.Items.Clear();
        foreach (var schedule in _context.Settings.SceneSchedules)
        {
            SchedulesList.Items.Add(new ListBoxItem
            {
                Content = DescribeSchedule(schedule),
                Tag = schedule,
            });
        }

        ScheduleSceneBox.ItemsSource = null;
        ScheduleSceneBox.ItemsSource = _context.Settings.Scenes;

        // 空列表时卡片不要撑满整页（不然是一大块空白卡片）。
        var empty = _context.Settings.SceneSchedules.Count == 0;
        SchedulesEmptyHost.Visibility = empty ? Visibility.Visible : Visibility.Collapsed;
        ListRow.Height = empty ? GridLength.Auto : new GridLength(1, GridUnitType.Star);
        UpdateActionStates();
    }

    /// <summary>没选中规则时，「更新选中 / 删除」不可点。</summary>
    private void UpdateActionStates()
    {
        var hasSelection = SchedulesList.SelectedItem is ListBoxItem { Tag: SceneSchedule };
        UpdateScheduleButton.IsEnabled = hasSelection;
        DeleteScheduleButton.IsEnabled = hasSelection;
    }

    private string DescribeSchedule(SceneSchedule schedule)
    {
        var scene = _context.Settings.Scenes.FirstOrDefault(s => s.Id == schedule.SceneId);
        var sceneName = scene?.Name ?? "（场景已删）";
        var days = schedule.Days.Count == 0 ? "每天" : string.Join(" ", schedule.Days.Select(DayLabel));
        var suffix = schedule.Enabled ? string.Empty : " 已停用";
        return $"{schedule.Time:hh\\:mm} → {sceneName}（{days}）{suffix}";
    }

    private void OnScheduleSelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        UpdateActionStates();

        if (SchedulesList.SelectedItem is not ListBoxItem { Tag: SceneSchedule schedule })
        {
            return;
        }

        ScheduleTimeBox.Text = schedule.Time.ToString("hh\\:mm");
        ScheduleSceneBox.SelectedValue = schedule.SceneId;
        ScheduleEnabledBox.IsChecked = schedule.Enabled;

        var boxes = DayBoxes;
        for (var i = 0; i < boxes.Length; i++)
        {
            boxes[i].IsChecked = schedule.Days.Contains(DayOrder[i]);
        }
    }

    private bool TryReadScheduleEditor(out TimeSpan time, out Scene scene, out List<DayOfWeek> days, out bool enabled)
    {
        time = default;
        scene = null!;
        days = new List<DayOfWeek>();
        enabled = ScheduleEnabledBox.IsChecked == true;

        if (!SceneSchedule.TryParseTime(ScheduleTimeBox.Text, out time))
        {
            Dialogs.Warn(this, "时间格式不对，请用 24 小时制，如 09:00。", "定时");
            return false;
        }

        if (ScheduleSceneBox.SelectedItem is not Scene picked)
        {
            Dialogs.Warn(this, "先选一个目标场景（没有场景就先去「场景」页创建）。", "定时");
            return false;
        }

        scene = picked;
        var boxes = DayBoxes;
        for (var i = 0; i < boxes.Length; i++)
        {
            if (boxes[i].IsChecked == true)
            {
                days.Add(DayOrder[i]);
            }
        }

        return true;
    }

    private void OnAddSchedule(object sender, RoutedEventArgs e)
    {
        if (!TryReadScheduleEditor(out var time, out var scene, out var days, out var enabled))
        {
            return;
        }

        var schedule = new SceneSchedule
        {
            SceneId = scene.Id,
            Time = time,
            Days = days,
            Enabled = enabled,
        };
        _context.SettingsSaver.SaveAndCommit(_context.Settings, s => s.SceneSchedules.Add(schedule));

        RefreshScheduleList();
        SchedulesList.SelectedItem = SchedulesList.Items[^1];
        ScheduleHint.Text = $"已添加定时：{time:hh\\:mm} → {scene.Name}。";
    }

    private void OnUpdateSchedule(object sender, RoutedEventArgs e)
    {
        if (SchedulesList.SelectedItem is not ListBoxItem { Tag: SceneSchedule schedule })
        {
            Dialogs.Info(this, "先在列表里选一条规则。", "定时");
            return;
        }

        if (!TryReadScheduleEditor(out var time, out var scene, out var days, out var enabled))
        {
            return;
        }

        // 草稿保存：按 id 找到草稿里对应的那一条改（草稿是副本，不能改 live 里的对象）。
        _context.SettingsSaver.SaveAndCommit(_context.Settings, s =>
        {
            var target = s.SceneSchedules.FirstOrDefault(x => x.Id == schedule.Id);
            if (target is null)
            {
                return;
            }

            target.SceneId = scene.Id;
            target.Time = time;
            target.Days = days;
            target.Enabled = enabled;
        });

        RefreshScheduleList();
        ScheduleHint.Text = $"已更新定时：{time:hh\\:mm} → {scene.Name}。";
    }

    private void OnDeleteSchedule(object sender, RoutedEventArgs e)
    {
        if (SchedulesList.SelectedItem is not ListBoxItem { Tag: SceneSchedule schedule })
        {
            Dialogs.Info(this, "先在列表里选一条规则。", "定时");
            return;
        }

        var answer = Dialogs.Confirm(this, "确定删除这条定时规则？", "删除定时");

        if (!answer)
        {
            return;
        }

        _context.SettingsSaver.SaveAndCommit(_context.Settings, s => s.SceneSchedules.Remove(schedule));
        RefreshScheduleList();
        ScheduleHint.Text = "已删除定时规则。";
    }
}
