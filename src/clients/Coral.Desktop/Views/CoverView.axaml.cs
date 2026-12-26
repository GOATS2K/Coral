using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views;

/// <summary>
/// The cover's dialog. It takes the dialog layer's whole height so it can sit in the middle. The picture is as large as
/// the window has room for, at most 712; the dialog is never narrower than its buttons.
/// </summary>
public partial class CoverView : UserControl
{
    /// <summary>The window's height less the picture: the title, the row under it, the buttons and 20 clear of each edge.</summary>
    private const double Around = 244, WholeLine = 26, Side = 24, Buttons = 552;

    private ModalLayer? _layer;

    public CoverView() => InitializeComponent();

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

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_layer is not null) Fit(_layer.Bounds.Size);
    }

    private void OnPick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is CoverDialog { CanPick: true } cover && TopLevel.GetTopLevel(this) is { } window)
            cover.Take(() => PictureInput.Pick(window.StorageProvider)).Forget();
    }

    private void OnLayerSize(object? sender, SizeChangedEventArgs e) => Fit(e.NewSize);

    private void Fit(Size window)
    {
        if (window.Width <= 0 || window.Height <= 0) return;
        Height = window.Height;
        var size = Math.Clamp(window.Height - Around - (DataContext is CoverDialog { HasWholeLine: true } ? WholeLine : 0), 200, 712);
        Picture.Width = Picture.Height = size;
        Root.Width = Math.Min(Math.Max(size, Buttons) + 2 * Side, window.Width - 32);
    }
}
