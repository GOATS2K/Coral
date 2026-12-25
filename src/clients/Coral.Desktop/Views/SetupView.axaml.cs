using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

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
    }

    private void FocusUsername()
    {
        if (!IsVisible || DataContext is not ViewModels.SetupViewModel { IsAccount: true }) return;
        // After layout, once the box is visible and can take focus.
        Avalonia.Threading.Dispatcher.UIThread.Post(() => this.FindControl<TextBox>("UsernameBox")?.Focus(), Avalonia.Threading.DispatcherPriority.Loaded);
    }
}
