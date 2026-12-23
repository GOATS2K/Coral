using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Markup.Xaml;

namespace Coral.Desktop.Views;

public partial class SignInView : UserControl
{
    public SignInView()
    {
        AvaloniaXamlLoader.Load(this);
        WindowDrag.Attach(this.FindControl<Panel>("DragArea")!);
        AttachedToVisualTree += (_, _) => this.FindControl<TextBox>("ServerBox")?.Focus();
    }
}
