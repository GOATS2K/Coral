using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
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
    private async void OnChangeLocation(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not DownloadsPageViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
        var start = await storage.TryGetFolderFromPathAsync(vm.Store.Location);
        var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Download location",
            AllowMultiple = false,
            SuggestedStartLocation = start,
        });
        if (picked is [var folder] && folder.TryGetLocalPath() is { } path) vm.ChangeLocation(path);
    }
}
