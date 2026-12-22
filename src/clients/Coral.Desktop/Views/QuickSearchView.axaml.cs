using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The quick search panel (<see cref="QuickSearchViewModel"/>) inside the modal layer. The field keeps focus: Up and
/// Down move the selection (the row comes into view), Enter picks. The mouse over a row selects it, a click picks it.
/// Esc, the scrim and Tab are the modal layer's.
/// </summary>
public partial class QuickSearchView : UserControl
{
    public static readonly StyledProperty<double> ListHeightProperty = AvaloniaProperty.Register<QuickSearchView, double>(nameof(ListHeight), 560);

    /// <summary>How tall the list may grow before it scrolls: 560, less in a short window.</summary>
    public double ListHeight { get => GetValue(ListHeightProperty); set => SetValue(ListHeightProperty, value); }

    public QuickSearchView()
    {
        InitializeComponent();
        AddHandler(KeyDownEvent, OnKey, RoutingStrategies.Tunnel);
        AddHandler(Button.ClickEvent, OnClick);
        AddHandler(PointerMovedEvent, OnPointerMoved, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private QuickSearchViewModel? Model => DataContext as QuickSearchViewModel;

    private void OnKey(object? sender, KeyEventArgs e)
    {
        if (Model is not { } vm || e.KeyModifiers != KeyModifiers.None) return;
        switch (e.Key)
        {
            case Key.Down or Key.Up:
                vm.Move(e.Key == Key.Down ? 1 : -1);
                Dispatcher.UIThread.Post(ShowSelected, DispatcherPriority.Loaded);
                e.Handled = true;
                break;
            // The Enter that ends an input method's composition is not a pick.
            case Key.Enter when !Composing():
                vm.Enter();
                e.Handled = true;
                break;
        }
    }

    /// <summary>The input method still has text it is composing in the field.</summary>
    private bool Composing() =>
        Field.GetVisualDescendants().OfType<TextPresenter>().FirstOrDefault() is { PreeditText.Length: > 0 };

    private void OnClick(object? sender, RoutedEventArgs e)
    {
        if (Model is not { } vm || e.Source is not Button b || !b.Classes.Contains("quickRow")) return;
        var row = b.Name == "ShowAllRow" ? vm.ShowAll : b.DataContext as QuickRow;
        if (row is null) return;
        e.Handled = true;
        vm.Pick(row);
    }

    private void OnPointerMoved(object? sender, PointerEventArgs e)
    {
        if (Model is not { } vm || e.Source is not Visual v) return;
        var b = v as Button ?? v.FindAncestorOfType<Button>();
        if (b is null || !b.Classes.Contains("quickRow")) return;
        var row = b.Name == "ShowAllRow" ? vm.ShowAll : b.DataContext as QuickRow;
        if (row is not null) vm.Hover(row);
    }

    /// <summary>Keeps the selected row inside the list's view.</summary>
    private void ShowSelected()
    {
        if (Model?.Selected is not { } row) return;
        var b = row.Kind == QuickKind.ShowAll ? this.FindControl<Button>("ShowAllRow")
            : List.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.DataContext == row && x.Classes.Contains("quickRow"));
        b?.BringIntoView();
    }
}
