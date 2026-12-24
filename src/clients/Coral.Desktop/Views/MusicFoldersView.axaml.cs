using Avalonia.Controls;
using Avalonia.Platform.Storage;
using Coral.Desktop.Services;

namespace Coral.Desktop.Views;

public partial class MusicFoldersView : UserControl
{
    public MusicFoldersView()
    {
        InitializeComponent();
        // The library on this computer: the system's folder picker adds the folder it picks.
        PickFolder.Click += (_, _) =>
        {
            if (DataContext is not ViewModels.MusicFoldersPageViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            vm.Shell.Guarded(async () =>
            {
                if (await FolderPicker.Pick(storage) is { } path) await vm.AddPicked(path);
            }).Forget();
        };
    }
}
