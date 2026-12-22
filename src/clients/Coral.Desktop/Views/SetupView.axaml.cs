using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;

namespace Coral.Desktop.Views;

public partial class SetupView : UserControl
{
    public SetupView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<Panel>("DragArea")!.PointerPressed += (_, e) =>
        {
            if (TopLevel.GetTopLevel(this) is Window w && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) w.BeginMoveDrag(e);
        };
        // Setup is in the window from the start, hidden: focus Username each time step 1 shows.
        DataContextChanged += (_, _) => FocusUsername();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty) FocusUsername();
        };
        // A server on this computer: the system's folder picker adds the folder it picks.
        this.FindControl<Button>("PickFolder")!.Click += async (_, _) =>
        {
            if (DataContext is not ViewModels.SetupViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            var picked = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Choose folder", AllowMultiple = false });
            if (picked is [var folder] && folder.TryGetLocalPath() is { } path) await vm.AddPicked(path);
        };
    }

    private void FocusUsername()
    {
        if (!IsVisible || DataContext is not ViewModels.SetupViewModel { IsAccount: true }) return;
        // After layout, once the box is visible and can take focus.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("UsernameBox")?.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
    }
}
