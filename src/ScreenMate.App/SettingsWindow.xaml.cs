using System.Windows;
using ScreenMate.Core.Settings;

namespace ScreenMate.App;

/// <summary>设置窗口：读取/保存 %APPDATA%\ScreenMate\settings.json。</summary>
public partial class SettingsWindow : Window
{
    private readonly SettingsStore _store;
    private readonly Action<AppSettings> _onSaved;

    public SettingsWindow(SettingsStore store, Action<AppSettings> onSaved)
    {
        InitializeComponent();
        _store = store;
        _onSaved = onSaved;

        ColumnsBox.Items.Add(2);
        ColumnsBox.Items.Add(3);
        ColumnsBox.Items.Add(4);

        var settings = _store.Load();
        ColumnsBox.SelectedItem = settings.DashboardColumns;
        GestureBox.Text = settings.GestureModifier;
        HotkeyBox.Text = settings.EmergencyHotkey;

        HintText.Text = "过界手势（长按修饰键解锁光标）将在下一版本生效；紧急恢复热键保存后立即重新注册。";
    }

    private void OnSave(object sender, RoutedEventArgs e)
    {
        var settings = _store.Load();
        settings.DashboardColumns = ColumnsBox.SelectedItem is int columns ? columns : 4;
        settings.GestureModifier = string.IsNullOrWhiteSpace(GestureBox.Text) ? "Alt" : GestureBox.Text.Trim();
        settings.EmergencyHotkey = string.IsNullOrWhiteSpace(HotkeyBox.Text) ? "Ctrl+Alt+M" : HotkeyBox.Text.Trim();

        _store.Save(settings);
        _onSaved(settings);
        DialogResult = true;
        Close();
    }

    private void OnCancel(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
