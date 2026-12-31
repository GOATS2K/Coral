using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>Burn to CD. Its settings are 880 wide and as tall as the tracks need, at most Coral's window less 32.</summary>
public partial class BurnCdView : UserControl
{
    private ModalLayer? _layer;

    public BurnCdView() => InitializeComponent();

    private BurnCdDialog? Dialog => DataContext as BurnCdDialog;

    private void OnDrive(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.DriveMenu());
    private void OnSpeed(object? sender, RoutedEventArgs e) => Show(sender, Dialog?.SpeedMenu());

    private static void Show(object? sender, IReadOnlyList<MenuEntry>? menu)
    {
        if (sender is Control anchor && menu is not null) MenuHost.Show(anchor, menu, atPointer: false);
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _layer = this.FindAncestorOfType<ModalLayer>();
        if (_layer is null) return;
        _layer.SizeChanged += OnLayerSize;
        Fit(_layer.Bounds.Size);
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_layer is not null) _layer.SizeChanged -= OnLayerSize;
        _layer = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLayerSize(object? sender, SizeChangedEventArgs e) => Fit(e.NewSize);

    private void Fit(Size window)
    {
        if (window.Width <= 0 || window.Height <= 0) return;
        Height = window.Height;
        Settings.Width = Math.Min(880, window.Width - 32);
        Settings.MaxHeight = Math.Max(0, window.Height - 32);
    }
}
