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
            var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose folder", AllowMultiple = false });
            if (picked is [var folder] && folder.TryGetLocalPath() is { } path) await vm.AddPicked(path);
        };
    }
}
