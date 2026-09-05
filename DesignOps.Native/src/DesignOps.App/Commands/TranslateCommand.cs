using System.Threading.Tasks;
using DesignOps.App.Workflows;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Commands;

public class TranslateCommand : IAppCommand
{
    private readonly TranslateWorkflow _workflow;

    public TranslateCommand(TranslateWorkflow workflow)
    {
        _workflow = workflow;
    }

    public string Id => "app.translate";
    public string Name => "Translate to Russian";
    public string Description => "Translate selected text to Russian using local backend";
    public string Icon => "Translate24"; // Wpf.Ui.Controls.SymbolRegular.Translate24

    public Task ExecuteAsync()
    {
        return _workflow.ExecuteAsync();
    }
}
