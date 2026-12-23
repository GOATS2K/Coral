using Avalonia.Controls;
using Avalonia.Markup.Xaml;

namespace Coral.Desktop.Views;

public partial class WelcomeView : UserControl
{
    public WelcomeView()
    {
        AvaloniaXamlLoader.Load(this);
        WindowDrag.Attach(this.FindControl<Panel>("DragArea")!);
    }
}
