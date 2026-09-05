using System.Threading.Tasks;
using System.Windows;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Commands;

public class QuitCommand : IAppCommand
{
    public string Id => "app.quit";
    public string Name => "Quit DesignOps";
    public string Description => "Exit the application completely";
    public string Icon => "Power24"; // Wpf.Ui.Controls.SymbolRegular.Power24

    public Task ExecuteAsync()
    {
        System.Windows.Application.Current.Shutdown();
        return Task.CompletedTask;
    }
}
