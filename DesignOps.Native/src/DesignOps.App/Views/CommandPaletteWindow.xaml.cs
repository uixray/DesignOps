using System;
using System.Windows;
using DesignOps.App.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using DesignOps.App.Workflows;
using System.Collections.Generic;
using DesignOps.App.Models;

namespace DesignOps.App.Views;

public partial class CommandPaletteWindow : Window
{
    private readonly IServiceProvider _serviceProvider;
    public CommandPaletteWindow(CommandPaletteViewModel viewModel, IServiceProvider serviceProvider)
    {
        InitializeComponent();
        Wpf.Ui.Appearance.SystemThemeWatcher.Watch(this);
        Wpf.Ui.Controls.WindowBackdrop.ApplyBackdrop(this, Wpf.Ui.Controls.WindowBackdropType.Acrylic);
        DataContext = viewModel;
        _serviceProvider = serviceProvider;
    }

    protected override void OnDeactivated(EventArgs e)
    {
        base.OnDeactivated(e);
        Hide();
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        SearchBox.Text = string.Empty;
        SearchBox.Focus();
    }

    private void SearchBox_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Down)
        {
            if (CommandsList.Items.Count > 0)
            {
                CommandsList.SelectedIndex = 0;
                var item = (System.Windows.Controls.ListBoxItem)CommandsList.ItemContainerGenerator.ContainerFromIndex(0);
                item?.Focus();
            }
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            if (CommandsList.Items.Count > 0)
            {
                ExecuteCommand(CommandsList.Items[0] as DesignOps.Core.Contracts.IAppCommand);
            }
            e.Handled = true;
        }
    }

    private void CommandsList_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape)
        {
            Hide();
            e.Handled = true;
        }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            ExecuteCommand(CommandsList.SelectedItem as DesignOps.Core.Contracts.IAppCommand);
            e.Handled = true;
        }
    }

    private void CommandsList_MouseDoubleClick(object sender, System.Windows.Input.MouseButtonEventArgs e)
    {
        if (CommandsList.SelectedItem is DesignOps.Core.Contracts.IAppCommand command)
        {
            ExecuteCommand(command);
        }
    }

    private async void ExecuteCommand(DesignOps.Core.Contracts.IAppCommand command)
    {
        if (command == null) return;
        Hide();

        // Give window time to hide and restore focus to the previous application
        await System.Threading.Tasks.Task.Delay(150);

        await command.ExecuteAsync();
    }
}
