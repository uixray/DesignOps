using System.IO;
using System.Windows;
using DesignOps.App.Services;
using DesignOps.Core.Settings;
using DesignOps.Core.Typography;
using DesignOps.Infrastructure.Settings;
using DesignOps.Windows.Services;
using Forms = System.Windows.Forms;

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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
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

            var store = new JsonSettingsStore(Path.Combine(dataDirectory, "settings.json"));
            var loaded = await store.LoadAsync();
            _hotkeys = new WindowsHotkeyService(preventAutoRepeat: true);
            _settings = new SettingsCoordinator(store, _hotkeys, loaded, ShowWorkbench);
            _workbench = new MainWindow(new LocalTypographyService(), new ClipboardWriter(Dispatcher), ShowSettings, loaded.Settings.TypographyProfile);
            MainWindow = _workbench;
            _settings.StateChanged += RefreshRuntimeStatus;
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
        menu.Items.Add("Открыть DesignOps", null, (_, _) => Dispatch(ShowWorkbench));
        _pauseItem = new Forms.ToolStripMenuItem("Приостановить горячую клавишу");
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
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Выйти", null, (_, _) => Dispatch(() => Shutdown()));
        _tray = new Forms.NotifyIcon
        {
            Icon = System.Drawing.SystemIcons.Application,
            Text = "DesignOps — типографика",
            ContextMenuStrip = menu,
            Visible = true
        };
        _tray.DoubleClick += (_, _) => Dispatch(ShowWorkbench);
    }

    private void Dispatch(Action action)
    {
        if (!Dispatcher.HasShutdownStarted) Dispatcher.Invoke(action);
    }

    private void RefreshRuntimeStatus()
    {
        if (_settings is null) return;
        _workbench?.SetRuntimeStatus(HotkeyLabel.Format(_settings.Current.PrimaryHotkey), _settings.IsPaused, _settings.HotkeyAvailable, _settings.Notice);
        if (_pauseItem is not null)
        {
            _pauseItem.Text = _settings.IsPaused ? "Включить горячую клавишу" : "Приостановить горячую клавишу";
            _pauseItem.Checked = _settings.IsPaused;
        }
        if (_tray is not null) _tray.Text = _settings.IsPaused ? "DesignOps — горячая клавиша на паузе" : "DesignOps — типографика";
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
