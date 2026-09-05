using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DesignOps.App.ViewModels;
using DesignOps.Core.Contracts;

namespace DesignOps.App.Views;

public partial class TypographyPaletteWindow : Window
{
    private readonly IClipboardService _clipboardService;

    public TypographyPaletteWindow(TypographyPaletteViewModel viewModel, IClipboardService clipboardService)
    {
        InitializeComponent();
        DataContext = viewModel;
        _clipboardService = clipboardService;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        Wpf.Ui.Controls.WindowBackdrop.ApplyBackdrop(this, Wpf.Ui.Controls.WindowBackdropType.Acrylic);
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Hide();
    }

    private async void SymbolsList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (SymbolsList.SelectedItem is TypographySymbol symbol)
        {
            SymbolsList.SelectedItem = null;
            Hide();

            // Give window time to hide
            await System.Threading.Tasks.Task.Delay(50);

            await _clipboardService.TypeText(symbol.Symbol);
        }
    }

    protected override void OnKeyDown(System.Windows.Input.KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Key == Key.Escape)
        {
            Hide();
        }
    }
}
