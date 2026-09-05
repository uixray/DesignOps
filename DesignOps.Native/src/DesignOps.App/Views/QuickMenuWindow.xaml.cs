using System;
using System.Windows;
using Microsoft.Extensions.DependencyInjection;
using DesignOps.App.Workflows;

namespace DesignOps.App.Views;

public partial class QuickMenuWindow : Window
{
    private readonly IServiceProvider _serviceProvider;

    public QuickMenuWindow(IServiceProvider serviceProvider)
    {
        InitializeComponent();
        Wpf.Ui.Appearance.SystemThemeWatcher.Watch(this);
        Wpf.Ui.Controls.WindowBackdrop.ApplyBackdrop(this, Wpf.Ui.Controls.WindowBackdropType.Acrylic);
        _serviceProvider = serviceProvider;
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        Hide();
    }

    private async void TypographButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        var workflow = _serviceProvider.GetRequiredService<TypographWorkflow>();
        await workflow.ExecuteAsync();
    }

    private void TypographyPaletteButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        var overlayService = _serviceProvider.GetRequiredService<DesignOps.Core.Contracts.IOverlayService>();
        overlayService.ShowTypographyPalette();
    }

    private async void TranslateButton_Click(object sender, RoutedEventArgs e)
    {
        Hide();
        var workflow = _serviceProvider.GetRequiredService<TranslateWorkflow>();
        await workflow.ExecuteAsync();
    }
}
