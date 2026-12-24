using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace Coral.Desktop.ViewModels;

/// <summary>Adding music: pick folders, then Done adds them all at once. Shown as a dialog and in the first setup.</summary>
public sealed partial class AddMusicWizard : ObservableObject
{
    public AddMusicWizard() => Chosen.CollectionChanged += (_, _) =>
    {
        OnPropertyChanged(nameof(HasChosen));
        OnPropertyChanged(nameof(Picking));
    };

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Picking))] private string _path = "";

    /// <summary>Albums without a name: Unknown Album, else the folder's name. For all the folders picked together.</summary>
    [ObservableProperty] private bool _unknownAlbum;

    /// <summary>With "Use this computer": the folders picked together in the system's window, before Add.</summary>
    public ObservableCollection<string> Chosen { get; } = [];

    public bool HasChosen => Chosen.Count > 0;

    /// <summary>A folder is picked but not on the list yet: Add is the next step.</summary>
    public bool Picking => HasChosen || Path.Trim().Length > 0;

    [RelayCommand] private void UseFolderName() => UnknownAlbum = false;
    [RelayCommand] private void UseUnknownAlbum() => UnknownAlbum = true;
}
