using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using DesignOps.App.Services;
using DesignOps.Core.Contracts;
using DesignOps.Core.Settings;
using DesignOps.Core.Typography;

namespace DesignOps.App;

public partial class SettingsWindow : Window
{
    private readonly SettingsCoordinator _coordinator;
    private HotkeyGesture _gesture;
    private bool _saving;

    public SettingsWindow(SettingsCoordinator coordinator)
    {
        _coordinator = coordinator;
        _gesture = coordinator.Current.PrimaryHotkey;
        InitializeComponent();
        HotkeyInput.Text = HotkeyLabel.Format(_gesture);
        DefaultProfile.SelectedIndex = coordinator.Current.TypographyProfile == TypographyProfile.English ? 1 : 0;
        if (coordinator.IsReadOnly)
        {
            HotkeyInput.IsEnabled = DefaultProfile.IsEnabled = SaveButton.IsEnabled = false;
            StatusText.Text = "Файл настроек создан более новой версией DesignOps. Сохранение отключено, чтобы не потерять эти настройки.";
        }
    }

    private void Hotkey_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (key is Key.Tab or Key.Escape) return;
        e.Handled = true;
        if (key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin) return;
        var modifiers = HotkeyModifiers.None;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Control)) modifiers |= HotkeyModifiers.Control;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Alt)) modifiers |= HotkeyModifiers.Alt;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) modifiers |= HotkeyModifiers.Shift;
        var virtualKey = (uint)KeyInterop.VirtualKeyFromKey(key);
        var candidate = new HotkeyGesture(modifiers, virtualKey);
        var supported = virtualKey is 0x20 or >= 0x30 and <= 0x39 or >= 0x41 and <= 0x5A or >= 0x70 and <= 0x7A;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Windows) || !supported || !SettingsValidator.IsValid(candidate))
        {
            StatusText.Text = "Используйте Ctrl или Alt и букву, цифру, пробел или F1–F11. Alt+Space зарезервировано Windows.";
            return;
        }
        _gesture = candidate;
        HotkeyInput.Text = HotkeyLabel.Format(candidate);
        StatusText.Text = "Доступность сочетания будет проверена при сохранении.";
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (_saving) return;
        _saving = true;
        SaveButton.IsEnabled = CancelButton.IsEnabled = HotkeyInput.IsEnabled = DefaultProfile.IsEnabled = false;
        StatusText.Text = "Сохранение…";
        try
        {
            var candidate = _coordinator.Current with
            {
                PrimaryHotkey = _gesture,
                TypographyProfile = DefaultProfile.SelectedIndex == 1 ? TypographyProfile.English : TypographyProfile.Russian
            };
            var result = await _coordinator.ApplyAsync(candidate);
            StatusText.Text = result.Message;
            if (result.Success)
            {
                _saving = false;
                DialogResult = true;
            }
        }
        finally
        {
            _saving = false;
            CancelButton.IsEnabled = true;
            SaveButton.IsEnabled = HotkeyInput.IsEnabled = DefaultProfile.IsEnabled = !_coordinator.IsReadOnly;
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        if (_saving) e.Cancel = true;
        base.OnClosing(e);
    }
}

public static class HotkeyLabel
{
    public static string Format(HotkeyGesture gesture)
    {
        var parts = new List<string>();
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Control)) parts.Add("Ctrl");
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Alt)) parts.Add("Alt");
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Shift)) parts.Add("Shift");
        if (gesture.Modifiers.HasFlag(HotkeyModifiers.Win)) parts.Add("Win");
        parts.Add(gesture.VirtualKey == 0x20 ? "Space" : KeyInterop.KeyFromVirtualKey((int)gesture.VirtualKey).ToString());
        return string.Join("+", parts);
    }
}
