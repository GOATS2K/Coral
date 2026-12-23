using Avalonia.Controls;
using Avalonia.Platform.Storage;

namespace Coral.Desktop.Views;

public partial class MusicFoldersView : UserControl
{
    public MusicFoldersView()
    {
        InitializeComponent();
        // The library on this computer: the system's folder picker adds the folder it picks.
        PickFolder.Click += async (_, _) =>
        {
            if (DataContext is not ViewModels.MusicFoldersPageViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            if (await FolderPicker.Pick(storage) is { } path) await vm.AddPicked(path);
        };
    }
}
