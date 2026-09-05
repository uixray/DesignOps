using CommunityToolkit.Mvvm.ComponentModel;

namespace DesignOps.App.ViewModels;

public partial class MainWindowViewModel : ObservableObject
{
    public HotkeysViewModel HotkeysViewModel { get; }

    public MainWindowViewModel(HotkeysViewModel hotkeysViewModel)
    {
        HotkeysViewModel = hotkeysViewModel;
    }
}
