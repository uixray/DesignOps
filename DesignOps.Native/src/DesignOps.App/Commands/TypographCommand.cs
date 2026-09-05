using System.Threading.Tasks;
using DesignOps.App.Workflows;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Commands;

public class TypographCommand : IAppCommand
{
    private readonly TypographWorkflow _workflow;

    public TypographCommand(TypographWorkflow workflow)
    {
        _workflow = workflow;
    }

    public string Id => "app.typograph";
    public string Name => "Typograph text";
    public string Description => "Format selected text with correct typography (quotes, dashes, etc.)";
    public string Icon => "TextFormat24"; // Wpf.Ui.Controls.SymbolRegular.TextFormat24

    public Task ExecuteAsync()
    {
        return _workflow.ExecuteAsync();
    }
}
