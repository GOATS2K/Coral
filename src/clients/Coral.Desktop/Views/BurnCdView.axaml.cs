using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;

namespace Coral.Desktop.Views;

/// <summary>The burn, in the middle of Coral's window.</summary>
public partial class BurnCdView : UserControl
{
    private ModalLayer? _layer;

    public BurnCdView() => InitializeComponent();

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _layer = this.FindAncestorOfType<ModalLayer>();
        if (_layer is null) return;
        _layer.SizeChanged += OnLayerSize;
        Height = _layer.Bounds.Height;
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_layer is not null) _layer.SizeChanged -= OnLayerSize;
        _layer = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnLayerSize(object? sender, SizeChangedEventArgs e) => Height = e.NewSize.Height;
}
