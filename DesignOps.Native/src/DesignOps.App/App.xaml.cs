using System.IO;
using System.Windows;
using DesignOps.App.Services;
using DesignOps.Core.Settings;
using DesignOps.Core.Typography;
using DesignOps.Core.Assistant;
using DesignOps.App.Assistant;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using DesignOps.Infrastructure.Settings;
using DesignOps.Windows.Services;
using Forms = System.Windows.Forms;
using ContextMenu = System.Windows.Controls.ContextMenu;
using MenuItem = System.Windows.Controls.MenuItem;

namespace DesignOps.App;

public partial class App : System.Windows.Application
{
    private Mutex? _instanceMutex;
    private bool _ownsMutex;
    private WindowsHotkeyService? _hotkeys;
    private SettingsCoordinator? _settings;
    private MainWindow? _workbench;
    private SettingsWindow? _settingsWindow;
    private Forms.NotifyIcon? _tray;
    private Forms.ToolStripMenuItem? _pauseItem;
    private DesktopAssistantHost? _assistant;
    private RuntimeSettingsWindow? _runtimeWindow;
    private string _dataDirectory = "";
    private readonly List<int> _commandHotkeyIds = [];
    private readonly List<string> _hotkeyConflicts = [];
    private CancellationTokenSource? _commandCancellation;
    private ContextMenu? _quickMenu;
    private bool _exiting;
    private PushToTalkService? _pushToTalk;
    private VoiceStatusWindow? _voiceStatus;
    private bool _pttRequested;
    private bool _pttTransitionBusy;
    private bool _pttActive;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args.Length > 0 && e.Args[0] == "--hotkey-test")
        {
            if (e.Args.Length != 2) { Shutdown(2); return; }
            Shutdown(await DesktopIntegrationRunner.RunHotkeyAsync(e.Args[1], Dispatcher));
            return;
        }
        if (e.Args.Length > 0 && e.Args[0] is "--desktop-test" or "--desktop-test-target")
        {
            if (e.Args.Length != 2) { Shutdown(2); return; }
            Shutdown(e.Args[0] == "--desktop-test"
                ? await DesktopIntegrationRunner.RunAsync(e.Args[1], Dispatcher)
                : await DesktopIntegrationRunner.RunTargetAsync(e.Args[1], Dispatcher));
            return;
        }
        if (e.Args.Length > 0 && e.Args[0] == "--smoke-test")
        {
            if (e.Args.Length != 2) { Shutdown(2); return; }
            Shutdown(await SmokeRunner.RunAsync(e.Args[1], Dispatcher));
            return;
        }

        try
        {
            string dataDirectory;
            if (e.Args.Length == 0)
                dataDirectory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DesignOps", "NativePreview");
            else if (e.Args.Length == 2 && e.Args[0] == "--data-dir")
                dataDirectory = Path.GetFullPath(e.Args[1]);
            else
                throw new ArgumentException("Используйте --data-dir <папка> для отдельного файла настроек.");

            _instanceMutex = new Mutex(false, @"Local\DesignOps.Native.Preview.SingleInstance");
            try { _ownsMutex = _instanceMutex.WaitOne(0); }
            catch (AbandonedMutexException) { _ownsMutex = true; }
            if (!_ownsMutex)
            {
                System.Windows.MessageBox.Show("DesignOps уже работает. Откройте окно через значок в трее.", "DesignOps", MessageBoxButton.OK, MessageBoxImage.Information);
                Shutdown();
                return;
            }

            _dataDirectory = dataDirectory;
            var store = new JsonSettingsStore(Path.Combine(dataDirectory, "settings.json"));
            var loaded = await store.LoadAsync();
            _hotkeys = new WindowsHotkeyService(preventAutoRepeat: true);
            _settings = new SettingsCoordinator(store, _hotkeys, loaded, () => { _assistant?.RememberTarget(); ShowWorkbench(); });
            var assistantStore = new RuntimePreferencesStore(Path.Combine(dataDirectory, "assistant.json"));
            var assistantPreferences = await assistantStore.LoadAsync();
            _assistant = new DesktopAssistantHost(Dispatcher, dataDirectory, assistantStore, assistantPreferences, ShowRuntimeSettings);
            _assistant.RememberTarget();
            _workbench = new MainWindow(new LocalTypographyService(), new ClipboardWriter(Dispatcher), ShowSettings, loaded.Settings.TypographyProfile);
            await _workbench.InitializeCommandCenterAsync(_assistant, dataDirectory);
            _workbench.VoiceStateChanged += (result, assistant) =>
            {
                if (assistant) return;
                if (result.IsRecording == false)
                {
                    _pttActive = false;
                    if (!_pttTransitionBusy) _pttRequested = false;
                    _voiceStatus?.Hide();
                    return;
                }
                if (_pttRequested || _pttActive)
                    _voiceStatus?.Update(result.Text.Length > 0 ? result.Text : result.Message);
            };
            _pushToTalk = new PushToTalkService(Dispatcher, PttRequested);
            MainWindow = _workbench;
            _settings.StateChanged += () => { ConfigureCommandHotkeys(); RefreshRuntimeStatus(); };
            _assistant.PreferencesChanged += () => { ConfigureCommandHotkeys(); RefreshRuntimeStatus(); };
            SetupTray();
            _settings.Start();
            ShowWorkbench();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            System.Windows.MessageBox.Show(
                ex is ArgumentException ? ex.Message : "Не удалось запустить DesignOps. Проверьте доступ к папке настроек и попробуйте снова.",
                "DesignOps", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
    }

    private void SetupTray()
    {
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("Открыть DesignOps", null, (_, _) => Dispatch(() => { _assistant?.RememberTarget(); ShowWorkbench(); }));
        foreach (var entry in new[] { ("AI-промпты", "ai"), ("Сниппеты", "snippets"), ("Агенты", "agents"), ("Навыки", "skills"), ("Конструктор промптов", "composer"), ("Буфер контекста", "buffer"), ("Символы", "symbols") })
        {
            var id = entry.Item2;
            menu.Items.Add(entry.Item1, null, (_, _) => Dispatch(() => HandleCommand(id)));
        }
        menu.Items.Add(new Forms.ToolStripSeparator());
        _pauseItem = new Forms.ToolStripMenuItem("Приостановить Design Mode");
        _pauseItem.Click += (_, _) => Dispatch(() =>
        {
            if (_settings is null) return;
            var result = _settings.TogglePause();
            if (!result.Success)
            {
                ShowWorkbench();
                _workbench?.SetRuntimeStatus(HotkeyLabel.Format(_settings.Current.PrimaryHotkey), _settings.IsPaused, _settings.HotkeyAvailable, result.Message);
            }
        });
        menu.Items.Add(_pauseItem);
        menu.Items.Add("Настройки", null, (_, _) => Dispatch(ShowSettings));
        menu.Items.Add("Горячие клавиши и модули", null, (_, _) => Dispatch(ShowRuntimeSettings));
        menu.Items.Add("Перезапустить", null, (_, _) => Dispatch(Restart));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выйти", null, (_, _) => Dispatch(() => RequestExit()));
        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "DesignOps — ассистент дизайнера",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => Dispatch(() => { _assistant?.RememberTarget(); ShowWorkbench(); });
    }

    private void Dispatch(Action action)
    {
        if (!Dispatcher.HasShutdownStarted) Dispatcher.Invoke(action);
    }

    private void RefreshRuntimeStatus()
    {
        if (_settings is null) return;
        var notices = new[] { _settings.Notice, _assistant?.PreferencesNotice,
            _hotkeyConflicts.Count > 0 ? "Не удалось назначить сочетания: " + string.Join(", ", _hotkeyConflicts) + ". Инструменты доступны в окне; измените сочетания или завершите AHK-версию." : null };
        _workbench?.SetRuntimeStatus(HotkeyLabel.Format(_settings.Current.PrimaryHotkey), _settings.IsPaused, _settings.HotkeyAvailable, string.Join(" ", notices.Where(x => !string.IsNullOrWhiteSpace(x))));
        if (_pauseItem is not null)
        {
            _pauseItem.Text = _settings.IsPaused ? "Включить Design Mode" : "Приостановить Design Mode";
            _pauseItem.Checked = _settings.IsPaused;
        }
        if (_tray is not null) _tray.Text = _settings.IsPaused ? "DesignOps — Design Mode на паузе" : "DesignOps — ассистент дизайнера";
    }

    private void ShowWorkbench()
    {
        if (_workbench is null) return;
        _workbench.Show();
        if (_workbench.WindowState == WindowState.Minimized) _workbench.WindowState = WindowState.Normal;
        _workbench.Activate();
    }

    private void ShowSettings()
    {
        if (_settings is null || _workbench is null) return;
        if (_settingsWindow is not null) { _settingsWindow.Activate(); return; }
        ShowWorkbench();
        _settingsWindow = new SettingsWindow(_settings) { Owner = _workbench };
        try
        {
            if (_settingsWindow.ShowDialog() == true) _workbench.SetProfile(_settings.Current.TypographyProfile);
        }
        finally { _settingsWindow = null; }
    }

    private void ShowRuntimeSettings()
    {
        if (_assistant is null || _workbench is null) return;
        if (_runtimeWindow is not null) { _runtimeWindow.Activate(); return; }
        ShowWorkbench();
        _runtimeWindow = new RuntimeSettingsWindow(_assistant, _dataDirectory) { Owner = _workbench };
        try { _runtimeWindow.ShowDialog(); }
        finally { _runtimeWindow = null; }
    }

    private void ConfigureCommandHotkeys()
    {
        if (_hotkeys is null || _assistant is null || _settings is null) return;
        foreach (var id in _commandHotkeyIds.ToArray())
        {
            try { _hotkeys.UnregisterHotkey(id); _commandHotkeyIds.Remove(id); }
            catch (System.ComponentModel.Win32Exception) { }
        }
        _hotkeyConflicts.Clear();
        var next = 1000;
        void Add(string gesture, string title, Action callback)
        {
            while (_commandHotkeyIds.Contains(next)) next++;
            var id = next++;
            if (!GestureParser.TryParse(gesture, out var parsed) || !_hotkeys.RegisterHotkey(id, parsed.Modifiers, parsed.VirtualKey, callback))
            { _hotkeyConflicts.Add(title + " (" + gesture + ")"); return; }
            _commandHotkeyIds.Add(id);
        }
        var prefs = _assistant.Preferences;
        if (_pushToTalk is not null)
        {
            var enabled = prefs.PushToTalkEnabled && prefs.VoiceEnabled && !_settings.IsPaused && !_exiting;
            if (enabled && !_pushToTalk.IsStarted && !_pushToTalk.TryStart()) _hotkeyConflicts.Add(_pushToTalk.Notice);
            _pushToTalk.Enabled = enabled;
        }
        foreach (var binding in prefs.Bindings.Where(b => b.Enabled))
        {
            if (binding.Id is not ("quick" or "mode") && (_settings.IsPaused || !prefs.LegacyHotkeysEnabled)) continue;
            var command = binding.Id;
            if (command is "voice" or "dictation" && !prefs.VoiceEnabled) continue;
            if (command is "ai" or "translate" && !prefs.AiEnabled) continue;
            Add(binding.Gesture, binding.Title, () => HandleCommand(command));
        }
        if (!_settings.IsPaused && prefs.LegacyHotkeysEnabled)
            foreach (var launcher in prefs.Launchers.Where(l => l.Hotkey.Length > 0))
                Add(launcher.Hotkey, launcher.Title, () => HandleLaunch(launcher));
        if (!_settings.IsPaused && prefs.SymbolHotkeysEnabled)
        {
            foreach (var symbol in new[] { ("Alt+-", "—"), ("Alt+Shift+-", "−"), ("Alt+.", "…"), ("Alt+Space", "\u00a0"), ("Ctrl+Alt+Space", "\u2009"), ("Alt+X", "×"), ("Alt+R", "₽"), ("Alt+[", "«"), ("Alt+]", "»"), ("Alt+'", "\u0301") })
            { var text = symbol.Item2; Add(symbol.Item1, symbol.Item1, () => HandleSymbol(text)); }
        }
    }

    private async void HandleSymbol(string text)
    {
        if (_exiting || _assistant is null || _commandCancellation is not null) return;
        _assistant.RememberTarget();
        if (_assistant.TargetDenied) return;
        try { var result = await _assistant.Selection.DirectUnicodeAsync(text); if (!result.Success) Notify(result.Message); }
        catch (InvalidOperationException) { Notify("Символ не удалось вставить. Повторите команду в нужном поле."); }
    }
    private async void HandleLaunch(LauncherEntry launcher)
    {
        if (_exiting || _assistant is null) return;
        var result = await _assistant.LaunchAsync(launcher.Target, launcher.Arguments);
        if (!result.Success) Notify(result.Message);
    }
    private async void HandleCommand(string command)
    {
        if (_exiting || _assistant is null || _workbench is null || _settings is null) return;
        if (command is not ("voice" or "dictation")) _assistant.RememberTarget();
        if (command == "quick") { ShowQuickMenu(); return; }
        if (command == "mode")
        {
            _commandCancellation?.Cancel();
            var state = _settings.TogglePause();
            if (_assistant.Preferences.SoundsEnabled) System.Media.SystemSounds.Asterisk.Play();
            if (!state.Success) Notify(state.Message);
            return;
        }
        if (_commandCancellation is not null) { Notify("Предыдущая команда ещё выполняется."); return; }
        using var cancellation = new CancellationTokenSource();
        _commandCancellation = cancellation;
        try
        {
            if (command is "case" or "typography" or "translate" or "buffer-save" or "figma")
            {
                var capture = await _assistant.CaptureSelectionAsync(cancellation.Token);
                if (!capture.Success) { Notify(capture.Message); return; }
                if (command == "buffer-save")
                { await _workbench.AddSelectionToBufferAsync(capture.Text, _assistant.ActiveApplicationName); Notify("Выделение добавлено в буфер контекста."); return; }
                if (command == "figma")
                { var opened = DesktopActions.OpenLink(capture.Text, preferFigma: true); if (!opened.Success) Notify(opened.Message); return; }
                if (command == "translate")
                { ShowWorkbench(); await _workbench.OpenCommandAsync("translate", capture.Text); return; }
                var transformed = command == "typography"
                    ? new LocalTypographyService().Transform(capture.Text, new TypographyOptions(_settings.Current.TypographyProfile)).Text
                    : CycleCase(capture.Text);
                var pasted = await _assistant.PasteAsync(transformed, cancellation.Token);
                if (!pasted.Success) { ShowWorkbench(); _workbench.SetCommandInput(capture.Text); Notify(pasted.Message); }
                return;
            }
            if (command is "voice" or "dictation")
            {
                var action = command == "voice" ? VoiceAction.ToggleAssistant : VoiceAction.ToggleDictation;
                var result = await _assistant.VoiceAsync(new(action), cancellation.Token);
                ShowWorkbench(); _workbench.ShowVoiceResult(result, assistant: command == "voice"); Notify(result.Message);
                return;
            }
            if (command == "plugins") { ShowPluginMenu(); return; }
            ShowWorkbench();
            await _workbench.OpenCommandAsync(command);
        }
        catch (OperationCanceledException) { Notify("Команда отменена."); }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception)
        { Notify("Команду не удалось завершить. Исходный текст сохранён; проверьте активное приложение."); }
        finally { _commandCancellation = null; }
    }
    private static string CycleCase(string text)
    {
        var upper = TextTools.Transform(text, TextTransformKind.Uppercase);
        var lower = TextTools.Transform(text, TextTransformKind.Lowercase);
        return text == upper ? lower : text == lower ? TextTools.Transform(text, TextTransformKind.TitleCase) : upper;
    }
    private void ShowQuickMenu()
    {
        _quickMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        foreach (var entry in new[] { ("AI-промпты", "ai"), ("Агенты", "agents"), ("Навыки", "skills"), ("Сниппеты", "snippets"), ("Конструктор промптов", "composer"), ("Буфер контекста", "buffer"), ("Символы", "symbols"), ("Типографика выделения", "typography"), ("Сменить регистр выделения", "case"), ("Перевести выделение", "translate"), ("Сохранить выделение в буфер", "buffer-save"), ("Открыть ссылку Figma", "figma"), ("Голос", "voice"), ("Design Mode: вкл. / пауза", "mode") })
        { var id = entry.Item2; var item = new MenuItem { Header = entry.Item1 }; item.Click += (_, _) => HandleCommand(id); menu.Items.Add(item); }
        menu.Items.Add(new Separator());
        var settings = new MenuItem { Header = "Горячие клавиши и модули" }; settings.Click += (_, _) => ShowRuntimeSettings(); menu.Items.Add(settings);
        _quickMenu = menu; menu.IsOpen = true;
    }
    private void ShowPluginMenu()
    {
        if (_assistant is null) return;
        _quickMenu?.SetCurrentValue(ContextMenu.IsOpenProperty, false);
        var menu = new ContextMenu { Placement = PlacementMode.MousePoint };
        foreach (var plugin in _assistant.Preferences.Plugins)
        {
            var selected = plugin;
            var item = new MenuItem { Header = selected.Title };
            item.Click += async (_, _) =>
            {
                await Task.Delay(150);
                var result = await DesktopActions.FigmaPluginAsync(selected.Command, selected.Subcommand);
                if (!result.Success) Notify(result.Message);
            };
            menu.Items.Add(item);
        }
        var configure = new MenuItem { Header = "Настроить плагины…" };
        configure.Click += (_, _) => ShowRuntimeSettings();
        menu.Items.Add(new Separator()); menu.Items.Add(configure);
        _quickMenu = menu; menu.IsOpen = true;
    }
    private void Notify(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        _tray?.ShowBalloonTip(3000, "DesignOps", message, Forms.ToolTipIcon.Info);
        if (_workbench?.IsVisible == true && _settings is not null)
            _workbench.SetRuntimeStatus(HotkeyLabel.Format(_settings.Current.PrimaryHotkey), _settings.IsPaused, _settings.HotkeyAvailable, message);
    }
    private void Restart() => RequestExit(restart: true);

    private void PttRequested(bool requested)
    {
        if (_exiting && requested) return;
        _pttRequested = requested;
        if (requested) _assistant?.RememberTarget();
        if (!_pttTransitionBusy) ProcessPttTransition();
    }

    private async void ProcessPttTransition()
    {
        if (_assistant is null || _workbench is null) return;
        _pttTransitionBusy = true;
        try
        {
            while (_pttRequested != _pttActive)
            {
                if (_pttRequested)
                {
                    _voiceStatus ??= new VoiceStatusWindow(); _voiceStatus.Update("Запускаю диктовку…");
                    var started = await _assistant.VoiceAsync(new(VoiceAction.StartDictation));
                    _workbench.UpdateVoiceState(started);
                    _pttActive = started.Success && started.IsRecording == true;
                    if (!_pttActive)
                    {
                        _pttRequested = false;
                        var cleanup = await _assistant.StopVoiceAsync();
                        _pttActive = !cleanup.Success;
                        if (cleanup.Success) _voiceStatus.Hide();
                        else
                        {
                            _voiceStatus.Update("Остановка не подтверждена · откройте Голос и нажмите «Отменить запись»");
                            ShowWorkbench(); _workbench.ShowVoiceResult(started);
                        }
                        Notify(started.Message + " " + cleanup.Message);
                        break;
                    }
                    _voiceStatus.Update("Слушаю · отпустите CapsLock или Win+Ctrl, чтобы закончить");
                }
                else
                {
                    _voiceStatus?.Update("Завершаю распознавание…");
                    var stopped = await _assistant.VoiceAsync(new(VoiceAction.StopDictation));
                    if (stopped.IsRecording != false)
                    {
                        _pttActive = true;
                        _voiceStatus?.Update("Остановка не подтверждена · откройте Голос и нажмите «Отменить запись»");
                        ShowWorkbench(); _workbench.ShowVoiceResult(stopped); Notify(stopped.Message);
                        break;
                    }
                    _pttActive = false; _voiceStatus?.Hide();
                    _workbench.UpdateVoiceState(stopped);
                    // Keep the dictation result available even when the original app lost focus.
                    ShowWorkbench(); _workbench.ShowVoiceResult(stopped);
                    Notify(stopped.Message);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or OperationCanceledException)
        {
            _pttRequested = false;
            var cleanup = await _assistant.StopVoiceAsync();
            _pttActive = !cleanup.Success;
            if (cleanup.Success) _voiceStatus?.Hide();
            else _voiceStatus?.Update("Остановка не подтверждена · откройте Голос и нажмите «Отменить запись»");
            Notify("Диктовку не удалось завершить. " + cleanup.Message);
        }
        finally { _pttTransitionBusy = false; }
    }

    private async void RequestExit(bool restart = false)
    {
        if (_exiting) return;
        _exiting = true;
        try
        {
            _commandCancellation?.Cancel();
            _pttRequested = false;
            if (_pushToTalk is not null) _pushToTalk.Enabled = false;
            while (_pttTransitionBusy) await Task.Delay(40);
            if (_workbench is not null) await _workbench.PrepareForShutdownAsync();
            if (_assistant is not null)
            {
                var voiceStopped = await _assistant.StopVoiceAsync();
                if (!voiceStopped.Success) throw new InvalidOperationException(voiceStopped.Message);
                await _assistant.Selection.WaitForIdleAsync();
            }
            if (restart && Environment.ProcessPath is { } executable)
            {
                var start = new System.Diagnostics.ProcessStartInfo(executable) { UseShellExecute = false };
                start.ArgumentList.Add("--data-dir"); start.ArgumentList.Add(_dataDirectory);
                if (_ownsMutex) { _instanceMutex?.ReleaseMutex(); _ownsMutex = false; }
                System.Diagnostics.Process.Start(start);
            }
            Shutdown();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException)
        { _exiting = false; if (_workbench is not null) _workbench.IsEnabled = true; ConfigureCommandHotkeys(); Notify("Завершение не удалось закончить. Остановите голосовую сессию, дождитесь текущей операции и повторите выход."); }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            if (_tray is not null)
            {
                _tray.Visible = false;
                _tray.ContextMenuStrip?.Dispose();
                _tray.Dispose();
            }
            _commandCancellation?.Cancel();
            _pushToTalk?.Dispose();
            _voiceStatus?.Close();
            _assistant?.Dispose();
            _hotkeys?.Dispose();
            _workbench?.CloseForShutdown();
        }
        finally
        {
            // Release only the one acquisition owned by this process/thread.
            if (_ownsMutex) { _instanceMutex?.ReleaseMutex(); _ownsMutex = false; }
            _instanceMutex?.Dispose();
            base.OnExit(e);
        }
    }
}
