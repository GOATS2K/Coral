using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>Burn to CD's window: 880 by 640, at most Coral's window less 32.</summary>
public partial class BurnCdView : UserControl
{
    private ModalLayer? _layer;

    public BurnCdView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (DataContext is BurnCdDialog dialog) dialog.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(BurnCdDialog.Now) && dialog.Now is { } now) Tracks.ContainerFromItem(now)?.BringIntoView();
            };
        };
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
        Root.Width = Math.Min(880, window.Width - 32);
        Root.Height = Math.Min(640, window.Height - 32);
    }
}
