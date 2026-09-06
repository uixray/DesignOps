using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using DesignOps.App.Assistant;
using DesignOps.App.Services;
using DesignOps.Windows.Services;
using Microsoft.Win32;
using WpfButton = System.Windows.Controls.Button;
using WpfCheckBox = System.Windows.Controls.CheckBox;
using WpfTextBox = System.Windows.Controls.TextBox;

namespace DesignOps.App;

public sealed class RuntimeSettingsWindow : Window
{
    private readonly DesktopAssistantHost _host;
    private readonly string _dataDirectory;
    private readonly ObservableCollection<BindingRow> _bindings;
    private readonly ObservableCollection<ContextRow> _contexts;
    private readonly ObservableCollection<PluginRow> _plugins;
    private readonly ObservableCollection<LauncherRow> _launchers;
    private readonly List<DataGrid> _grids = [];
    private readonly WpfCheckBox _legacy = new() { Content = "Горячие клавиши AHK (F15–F19, команды текста и приложений)" };
    private readonly WpfCheckBox _symbols = new() { Content = "Прямой ввод символов через Alt · может пересекаться с сочетаниями редакторов" };
    private readonly WpfCheckBox _ai = new() { Content = "AI-ассистент" };
    private readonly WpfCheckBox _voice = new() { Content = "Голосовой модуль" };
    private readonly WpfCheckBox _pushToTalk = new() { Content = "Диктовка удержанием CapsLock или Win+Ctrl · меняет обычное действие CapsLock" };
    private readonly WpfCheckBox _sounds = new() { Content = "Звук при переключении Design Mode" };
    private readonly WpfCheckBox _autostart = new() { Content = "Запускать DesignOps при входе в Windows" };
    private readonly WpfTextBox _denylist = new();
    private readonly WpfTextBox _voiceUrl = new();
    private readonly WpfTextBox _python = new();
    private readonly WpfTextBox _backend = new();
    private readonly TextBlock _notice = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 10) };
    private readonly WpfButton _save = new() { Content = "Сохранить", MinWidth = 130, Padding = new Thickness(14, 8, 14, 8) };

    public RuntimeSettingsWindow(DesktopAssistantHost host, string dataDirectory)
    {
        _host = host; _dataDirectory = dataDirectory;
        Title = "DesignOps · Горячие клавиши и модули";
        Width = 1080; Height = 760; MinWidth = 850; MinHeight = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var prefs = host.Preferences;
        _bindings = new(prefs.Bindings.Select(x => new BindingRow { Id = x.Id, Title = x.Title, Gesture = x.Gesture, Enabled = x.Enabled }));
        _contexts = new(prefs.ContextRules.Select(x => new ContextRow { Process = x.ProcessName, Instruction = x.Instruction }));
        _plugins = new(prefs.Plugins.Select(x => new PluginRow { Id = x.Id, Title = x.Title, Command = x.Command, Subcommand = x.Subcommand }));
        _launchers = new(prefs.Launchers.Select(x => new LauncherRow { Id = x.Id, Title = x.Title, Target = x.Target, Arguments = x.Arguments, Hotkey = x.Hotkey }));
        _legacy.IsChecked = prefs.LegacyHotkeysEnabled; _symbols.IsChecked = prefs.SymbolHotkeysEnabled;
        _ai.IsChecked = prefs.AiEnabled; _voice.IsChecked = prefs.VoiceEnabled; _sounds.IsChecked = prefs.SoundsEnabled; _autostart.IsChecked = prefs.AutostartEnabled;
        _pushToTalk.IsChecked = prefs.PushToTalkEnabled;
        _denylist.Text = prefs.DeniedProcesses; _voiceUrl.Text = prefs.VoiceBackendUrl; _python.Text = prefs.VoicePythonPath; _backend.Text = prefs.VoiceBackendPath;
        var layout = new DockPanel { Margin = new Thickness(24) };
        var footer = new StackPanel(); DockPanel.SetDock(footer, Dock.Bottom);
        footer.Children.Add(_notice);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = System.Windows.HorizontalAlignment.Right };
        var close = new WpfButton { Content = "Закрыть", MinWidth = 110, Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(14, 8, 14, 8) };
        close.Click += (_, _) => Close(); _save.Click += Save_Click;
        buttons.Children.Add(_save); buttons.Children.Add(close); footer.Children.Add(buttons); layout.Children.Add(footer);
        var tabs = new TabControl(); layout.Children.Add(tabs);
        tabs.Items.Add(Tab("Хоткеи", Grid(_bindings, false, ("Вкл.", "Enabled", 55), ("Команда", "Title", 300), ("Сочетание", "Gesture", 230)),
            "Сочетания Ctrl+Alt+N, F19 и AHK-формат ^!n поддерживаются. При конфликте команда остаётся доступной в окне. Главный хоткей настраивается отдельно."));
        tabs.Items.Add(Tab("Приложения", Grid(_launchers, true, ("Название", "Title", 150), ("EXE / URI", "Target", 300), ("Аргументы", "Arguments", 150), ("Хоткей", "Hotkey", 140)),
            "Локальный EXE запускается напрямую, аргументы задаются отдельно. Выберите путь на своём компьютере; ссылки открываются только по явной команде."));
        tabs.Items.Add(Tab("Контекст", Grid(_contexts, true, ("Процесс", "Process", 190), ("Инструкция ассистенту", "Instruction", 630)),
            "Правило добавляется к AI-запросу только при включённом контексте приложения. Заголовки окон и содержимое документов автоматически не считываются."));
        var pluginContent = new DockPanel();
        var pluginGrid = Grid(_plugins, true, ("Название", "Title", 200), ("Команда Figma", "Command", 260), ("Подкоманда", "Subcommand", 260));
        var runPlugin = new WpfButton { Content = "Запустить выбранный плагин в Figma", Margin = new Thickness(0, 10, 0, 0), Padding = new Thickness(12, 8, 12, 8) };
        DockPanel.SetDock(runPlugin, Dock.Bottom); pluginContent.Children.Add(runPlugin); pluginContent.Children.Add(pluginGrid);
        runPlugin.Click += async (_, _) =>
        {
            if (pluginGrid.SelectedItem is not PluginRow row) { _notice.Text = "Выберите плагин."; return; }
            _notice.Text = "Переключитесь на Figma; команда будет вызвана через 3 секунды…";
            runPlugin.IsEnabled = false;
            try { await Task.Delay(3000); var result = await DesktopActions.FigmaPluginAsync(row.Command, row.Subcommand); _notice.Text = result.Message; }
            finally { runPlugin.IsEnabled = true; }
        };
        tabs.Items.Add(Tab("Figma", pluginContent, "Плагин должен быть установлен в Figma. Команда использует Quick actions (Ctrl+/) и запускается только в активной Figma."));
        var modules = new StackPanel();
        foreach (var control in new WpfCheckBox[] { _legacy, _symbols, _ai, _voice, _pushToTalk, _sounds, _autostart }) { control.Margin = new Thickness(0, 0, 0, 12); modules.Children.Add(control); }
        AddField(modules, "Не захватывать выделение из процессов (через ;)", _denylist);
        AddField(modules, "Адрес голосового backend (только localhost)", _voiceUrl);
        AddField(modules, "Python для голосового модуля", _python, ".exe");
        AddField(modules, "Совместимый backend.py", _backend, ".py");
        modules.Children.Add(new TextBlock { Text = "Голос использует отдельный SpeechKit/Yandex Realtime backend. Его зависимости и .env настраиваются в выбранной папке. Микрофон включается только по команде записи; автоматический старт приложения запись не начинает.", TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 10, 0, 0) });
        tabs.Items.Add(Tab("Модули и голос", new ScrollViewer { Content = modules, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }, "Локальные инструменты работают без AI-провайдеров и голосового backend."));
        Content = layout;
    }

    private static TabItem Tab(string title, UIElement content, string description)
    {
        var dock = new DockPanel { Margin = new Thickness(16) };
        var caption = new TextBlock { Text = description, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 16) };
        DockPanel.SetDock(caption, Dock.Top); dock.Children.Add(caption); dock.Children.Add(content);
        return new TabItem { Header = title, Content = dock, Padding = new Thickness(12, 8, 12, 8) };
    }
    private DataGrid Grid(object source, bool allowAdd, params (string Title, string Property, int Width)[] columns)
    {
        var grid = new DataGrid { ItemsSource = (System.Collections.IEnumerable)source, AutoGenerateColumns = false, CanUserAddRows = allowAdd,
            CanUserDeleteRows = allowAdd, HeadersVisibility = DataGridHeadersVisibility.Column, MinRowHeight = 40, SelectionMode = DataGridSelectionMode.Single,
            HorizontalGridLinesBrush = System.Windows.Media.Brushes.LightGray, VerticalGridLinesBrush = System.Windows.Media.Brushes.Transparent };
        foreach (var column in columns)
        {
            var binding = new System.Windows.Data.Binding(column.Property) { UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged };
            if (column.Property == "Enabled") grid.Columns.Add(new DataGridCheckBoxColumn { Header = column.Title, Binding = binding, Width = column.Width });
            else grid.Columns.Add(new DataGridTextColumn { Header = column.Title, Binding = binding, Width = column.Width, IsReadOnly = column.Property == "Title" && !allowAdd });
        }
        _grids.Add(grid); return grid;
    }
    private void AddField(StackPanel panel, string title, WpfTextBox editor, string? extension = null)
    {
        panel.Children.Add(new TextBlock { Text = title, Margin = new Thickness(0, 10, 0, 6) });
        var dock = new DockPanel();
        if (extension is not null)
        {
            var browse = new WpfButton { Content = "Выбрать…", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
            DockPanel.SetDock(browse, Dock.Right); dock.Children.Add(browse);
            browse.Click += (_, _) => { var dialog = new Microsoft.Win32.OpenFileDialog { Filter = $"Файл {extension}|*{extension}", CheckFileExists = true }; if (dialog.ShowDialog(this) == true) editor.Text = dialog.FileName; };
        }
        editor.MinHeight = 34; editor.Padding = new Thickness(6); dock.Children.Add(editor); panel.Children.Add(dock);
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        _save.IsEnabled = false;
        try
        {
            foreach (var grid in _grids) { grid.CommitEdit(DataGridEditingUnit.Cell, true); grid.CommitEdit(DataGridEditingUnit.Row, true); }
            foreach (var binding in _bindings.Where(x => x.Enabled))
                if (!GestureParser.TryParse(binding.Gesture, out _)) { _notice.Text = $"Неверное сочетание: {binding.Title}."; return; }
            foreach (var launcher in _launchers.Where(x => x.Hotkey.Length > 0))
                if (!GestureParser.TryParse(launcher.Hotkey, out _)) { _notice.Text = $"Неверное сочетание приложения: {launcher.Title}."; return; }
            if (!Uri.TryCreate(_voiceUrl.Text, UriKind.Absolute, out var voiceUri) || !voiceUri.IsLoopback || voiceUri.Scheme != "http" || voiceUri.UserInfo.Length > 0)
            { _notice.Text = "Голосовой backend должен использовать http://localhost:порт или http://127.0.0.1:порт."; return; }
            var candidate = _host.Preferences with
            {
                Bindings = _bindings.Select(x => new CommandBinding(x.Id, x.Title, x.Gesture.Trim(), x.Enabled)).ToArray(),
                Launchers = _launchers.Where(x => !string.IsNullOrWhiteSpace(x.Title) && !string.IsNullOrWhiteSpace(x.Target)).Select(x => new LauncherEntry(x.Id, x.Title.Trim(), x.Target.Trim(), x.Arguments, x.Hotkey.Trim())).ToArray(),
                ContextRules = _contexts.Where(x => !string.IsNullOrWhiteSpace(x.Process)).Select(x => new ContextRule(Path.GetFileNameWithoutExtension(x.Process.Trim()), x.Instruction)).ToArray(),
                Plugins = _plugins.Where(x => !string.IsNullOrWhiteSpace(x.Title) && !string.IsNullOrWhiteSpace(x.Command)).Select(x => new PluginEntry(x.Id, x.Title, x.Command, x.Subcommand)).ToArray(),
                LegacyHotkeysEnabled = _legacy.IsChecked == true, SymbolHotkeysEnabled = _symbols.IsChecked == true,
                AiEnabled = _ai.IsChecked == true, VoiceEnabled = _voice.IsChecked == true, SoundsEnabled = _sounds.IsChecked == true,
                PushToTalkEnabled = _pushToTalk.IsChecked == true,
                AutostartEnabled = _autostart.IsChecked == true, DeniedProcesses = _denylist.Text,
                VoiceBackendUrl = _voiceUrl.Text.Trim().TrimEnd('/'), VoicePythonPath = _python.Text.Trim(), VoiceBackendPath = _backend.Text.Trim()
            };
            var previous = _host.Preferences;
            var result = await _host.SavePreferencesAsync(candidate);
            _notice.Text = result.Message;
            if (result.Success && candidate.AutostartEnabled != previous.AutostartEnabled)
            {
                try
                {
                    using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run");
                    if (candidate.AutostartEnabled)
                    {
                        var executable = Environment.ProcessPath ?? throw new InvalidOperationException();
                        key.SetValue("DesignOpsNative", $"\"{executable}\" --data-dir \"{_dataDirectory}\"");
                    }
                    else key.DeleteValue("DesignOpsNative", false);
                }
                catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException or System.Security.SecurityException)
                {
                    await _host.SavePreferencesAsync(candidate with { AutostartEnabled = previous.AutostartEnabled });
                    _autostart.IsChecked = previous.AutostartEnabled;
                    _notice.Text = "Настройки сохранены, но автозапуск изменить не удалось.";
                }
            }
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException) { _notice.Text = "Не удалось сохранить. Проверьте заполненные поля."; }
        finally { _save.IsEnabled = true; }
    }

    public sealed class BindingRow { public string Id { get; set; } = ""; public string Title { get; set; } = ""; public string Gesture { get; set; } = ""; public bool Enabled { get; set; } = true; }
    public sealed class ContextRow { public string Process { get; set; } = ""; public string Instruction { get; set; } = ""; }
    public sealed class PluginRow { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Title { get; set; } = ""; public string Command { get; set; } = ""; public string Subcommand { get; set; } = ""; }
    public sealed class LauncherRow { public string Id { get; set; } = Guid.NewGuid().ToString("N"); public string Title { get; set; } = ""; public string Target { get; set; } = ""; public string Arguments { get; set; } = ""; public string Hotkey { get; set; } = ""; }
}
