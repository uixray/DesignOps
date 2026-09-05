using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using DesignOps.App.Models;

namespace DesignOps.App.ViewModels;

public partial class HotkeysViewModel : ObservableObject
{
    public ObservableCollection<HotkeyItem> Hotkeys { get; } = new ObservableCollection<HotkeyItem>();
}
