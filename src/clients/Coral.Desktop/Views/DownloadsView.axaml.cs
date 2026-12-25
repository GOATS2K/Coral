using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class DownloadsView : UserControl
{
    public DownloadsView() => InitializeComponent();

    /// <summary>New downloads' ⌄: Ask, Original quality, AAC 320 kbps.</summary>
    private void OnNewDownloads(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DownloadsPageViewModel vm) MenuHost.Show(NewDownloadsButton, vm.NewDownloadsMenu(), atPointer: false, width: 220);
    }

    /// <summary>Location's Change…: the system folder picker.</summary>
    private void OnChangeLocation(object? sender, RoutedEventArgs e)
    {
        if (DataContext is DownloadsPageViewModel vm && TopLevel.GetTopLevel(this)?.StorageProvider is { } storage)
            vm.Shell.Guarded(() => ChangeLocation(vm, storage)).Forget();
    }

    private static async Task ChangeLocation(DownloadsPageViewModel vm, IStorageProvider storage)
    {
        var start = await storage.TryGetFolderFromPathAsync(vm.Store.Location);
        var picked = await FolderPicker.Pick(storage, new FolderPickerOpenOptions
        {
            Title = "Download location",
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        if (picked is { } path) vm.ChangeLocation(path);
    }
}
