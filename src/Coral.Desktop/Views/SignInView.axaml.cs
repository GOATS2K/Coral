using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

namespace Coral.Desktop.Views;

public partial class SignInView : UserControl
{
    public SignInView()
    {
        AvaloniaXamlLoader.Load(this);
        this.FindControl<Panel>("DragArea")!.PointerPressed += (_, e) =>
        {
            if (TopLevel.GetTopLevel(this) is Window w && e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) w.BeginMoveDrag(e);
        };
        AttachedToVisualTree += (_, _) => this.FindControl<TextBox>("ServerBox")?.Focus();
        // The not-set-up line's address opens in the default browser.
        this.FindControl<Button>("SetupLink")!.Click += async (_, _) =>
        {
            if (DataContext is ViewModels.SignInViewModel { SetupUri: { } uri } && TopLevel.GetTopLevel(this) is { } top)
                await top.Launcher.LaunchUriAsync(uri);
        };
    }
}
