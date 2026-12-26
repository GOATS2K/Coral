using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class AddMusicView : UserControl
{
    private bool _enterDown;
    private AddMusicWizard? _wizard;

    public AddMusicView()
    {
        InitializeComponent();
        // Another folder's list starts at its top.
        Folders.ItemsView.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) Browse.ScrollToHome();
        };
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_wizard is not null) _wizard.Refused -= ShowProblem;
        _wizard = DataContext as AddMusicWizard;
        if (_wizard is not null) _wizard.Refused += ShowProblem;
    }

    /// <summary>The first folder with a problem gets the focus, in view: the list may be longer than its box.</summary>
    private void ShowProblem() => Dispatcher.UIThread.Post(() =>
    {
        if (_wizard?.Picked.FirstOrDefault(f => f.HasError) is { } folder)
            PickedFolders.ContainerFromItem(folder)?.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Focusable)?.Focus(NavigationMethod.Tab);
    }, DispatcherPriority.Loaded); // once the rows with an error have grown

    /// <summary>Combine: Done is next, in the dialog and on the setup page.</summary>
    private void OnCombine(object? sender, RoutedEventArgs e)
    {
        if (_wizard is not { Busy: false } wizard || (sender as Control)?.DataContext is not PickedFolder folder) return;
        folder.Combine();
        TopLevel.GetTopLevel(this)?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Command == wizard.DoneCommand && b.IsEffectivelyVisible)?.Focus();
    }

    /// <summary>Enter in the field adds the folder, or is Done with an empty one: once for each press of the key.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Enter || e.Source is not TextBox || DataContext is not AddMusicWizard wizard) return;
        e.Handled = true;
        if (_enterDown) return;
        _enterDown = true;
        wizard.Enter();
    }

    protected override void OnKeyUp(KeyEventArgs e)
    {
        base.OnKeyUp(e);
        if (e.Key == Key.Enter) _enterDown = false;
    }
}
