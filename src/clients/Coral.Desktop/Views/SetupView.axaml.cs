using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;
using Avalonia.Platform.Storage;
using Coral.Desktop.Services;

namespace Coral.Desktop.Views;

public partial class SetupView : UserControl
{
    public SetupView()
    {
        AvaloniaXamlLoader.Load(this);
        WindowDrag.Attach(this.FindControl<Panel>("DragArea")!);
        // Setup is in the window from the start, hidden: focus Username each time step 1 shows.
        DataContextChanged += (_, _) => FocusUsername();
        PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty) FocusUsername();
        };
        // A server on this computer: the system's folder picker adds the folder it picks.
        this.FindControl<Button>("PickFolder")!.Click += (_, _) =>
        {
            if (DataContext is not ViewModels.SetupViewModel vm || TopLevel.GetTopLevel(this)?.StorageProvider is not { } storage) return;
            vm.Shell.Guarded(async () =>
            {
                if (await FolderPicker.Pick(storage) is { } path) await vm.AddPicked(path);
            }).Forget();
        };
    }

    private void FocusUsername()
    {
        if (!IsVisible || DataContext is not ViewModels.SetupViewModel { IsAccount: true }) return;
        // After layout, once the box is visible and can take focus.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("UsernameBox")?.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
    }
}
