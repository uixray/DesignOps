using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;

namespace DesignOps.App.ViewModels;

public class TypographySymbol
{
    public string Symbol { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string Hotkey { get; set; } = string.Empty;
}

public partial class TypographyPaletteViewModel : ObservableObject
{
    [ObservableProperty]
    private ObservableCollection<TypographySymbol> _symbols = new();

    public TypographyPaletteViewModel()
    {
        Symbols.Add(new TypographySymbol { Symbol = "…", Name = "Ellipsis", Hotkey = "Alt + ." });
        Symbols.Add(new TypographySymbol { Symbol = "«", Name = "Left Guillemet", Hotkey = "Alt + ," });
        Symbols.Add(new TypographySymbol { Symbol = "»", Name = "Right Guillemet", Hotkey = "Alt + /" });
        Symbols.Add(new TypographySymbol { Symbol = "—", Name = "Em Dash", Hotkey = "Alt + -" });
        Symbols.Add(new TypographySymbol { Symbol = "−", Name = "Minus Sign", Hotkey = "Alt + Shift + -" });
        Symbols.Add(new TypographySymbol { Symbol = "₽", Name = "Ruble", Hotkey = "Alt + R" });
        Symbols.Add(new TypographySymbol { Symbol = "©", Name = "Copyright", Hotkey = "Alt + C" });
        Symbols.Add(new TypographySymbol { Symbol = "×", Name = "Multiplication", Hotkey = "Alt + X" });
        Symbols.Add(new TypographySymbol { Symbol = "[", Name = "Left Bracket", Hotkey = "Alt + [" });
        Symbols.Add(new TypographySymbol { Symbol = "]", Name = "Right Bracket", Hotkey = "Alt + ]" });
        Symbols.Add(new TypographySymbol { Symbol = "́", Name = "Stress mark", Hotkey = "Alt + '" });
        Symbols.Add(new TypographySymbol { Symbol = "#", Name = "Hash", Hotkey = "Alt + H" });
    }
}
