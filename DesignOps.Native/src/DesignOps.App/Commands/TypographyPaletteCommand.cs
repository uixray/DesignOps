using System.Threading.Tasks;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Commands;

public class TypographyPaletteCommand : IAppCommand
{
    private readonly IOverlayService _overlayService;

    public TypographyPaletteCommand(IOverlayService overlayService)
    {
        _overlayService = overlayService;
    }

    public string Id => "app.typographypalette";
    public string Name => "Typography Palette";
    public string Description => "Show the table of typography hotkeys and symbols";
    public string Icon => "TextFont24"; // Wpf.Ui.Controls.SymbolRegular.TextFont24

    public Task ExecuteAsync()
    {
        _overlayService.ShowTypographyPalette();
        return Task.CompletedTask;
    }
}
