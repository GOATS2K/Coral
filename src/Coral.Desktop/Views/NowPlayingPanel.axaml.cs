using Avalonia.Controls;
using Avalonia.Markup.Xaml;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class NowPlayingPanel : UserControl
{
    public NowPlayingPanel()
    {
        AvaloniaXamlLoader.Load(this);
        var shell = () => TopLevel.GetTopLevel(this)?.DataContext as ShellViewModel;
        this.FindControl<Button>("CloseButton")!.Click += (_, _) => { if (shell() is { } s) s.NowPlayingOpen = false; };
        this.FindControl<Button>("SeeAllButton")!.Click += (_, _) => shell()?.GoQueueCommand.Execute(null);
    }
}
