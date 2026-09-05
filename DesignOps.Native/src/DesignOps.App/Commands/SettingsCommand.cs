using System.Threading.Tasks;
using System.Windows;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Commands;

public class SettingsCommand : IAppCommand
{
    private readonly MainWindow _mainWindow;

    public SettingsCommand(MainWindow mainWindow)
    {
        _mainWindow = mainWindow;
    }

    public string Id => "app.settings";
    public string Name => "Open Settings";
    public string Description => "Open the main configuration window";
    public string Icon => "Settings24"; // Wpf.Ui.Controls.SymbolRegular.Settings24

    public Task ExecuteAsync()
    {
        System.Windows.Application.Current.Dispatcher.Invoke(() =>
        {
            _mainWindow.Show();
            if (_mainWindow.WindowState == WindowState.Minimized)
                _mainWindow.WindowState = WindowState.Normal;
            _mainWindow.Activate();
        });
        return Task.CompletedTask;
    }
}
