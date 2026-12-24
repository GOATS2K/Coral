using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

public partial class AddMusicView : UserControl
{
    private bool _enterDown;

    public AddMusicView()
    {
        InitializeComponent();
        // Another folder's list starts at its top.
        Folders.ItemsView.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Reset) Browse.ScrollToHome();
        };
    }

    /// <summary>Enter adds the folder in the field, or is Done with an empty one: once for each press of the key.</summary>
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Enter || DataContext is not AddMusicWizard wizard) return;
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
