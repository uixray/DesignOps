using CommunityToolkit.Mvvm.ComponentModel;
using System.Collections.ObjectModel;
using DesignOps.Core.Contracts;

namespace DesignOps.App.ViewModels;

public partial class CommandPaletteViewModel : ObservableObject
{
    private readonly ICommandRegistry _registry;

    public CommandPaletteViewModel(ICommandRegistry registry)
    {
        _registry = registry;
        UpdateCommands();
    }

    [ObservableProperty]
    private string _searchText = string.Empty;

    public ObservableCollection<IAppCommand> Commands { get; } = new();

    partial void OnSearchTextChanged(string value)
    {
        UpdateCommands();
    }

    private void UpdateCommands()
    {
        Commands.Clear();
        foreach (var cmd in _registry.SearchCommands(SearchText))
        {
            Commands.Add(cmd);
        }
    }
}
