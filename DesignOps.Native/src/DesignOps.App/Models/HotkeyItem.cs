using CommunityToolkit.Mvvm.ComponentModel;

namespace DesignOps.App.Models;

public partial class HotkeyItem : ObservableObject
{
    [ObservableProperty]
    private string name = string.Empty;

    [ObservableProperty]
    private string keyCombination = string.Empty;

    [ObservableProperty]
    private string status = string.Empty;
}
