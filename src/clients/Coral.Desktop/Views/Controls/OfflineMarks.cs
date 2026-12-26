using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Views.Controls;

/// <summary>
/// Offline: <c>c:Offline.Target</c> greys a card, row or cell at .4 while Coral is offline and none of it is
/// on this computer. It still opens; the player skips what can't play.
/// </summary>
public static class Offline
{
    public static readonly AttachedProperty<MenuTarget?> TargetProperty =
        AvaloniaProperty.RegisterAttached<Control, MenuTarget?>("Target", typeof(Offline));

    private static readonly AttachedProperty<PropertyChangedEventHandler?> HandlerProperty =
        AvaloniaProperty.RegisterAttached<Control, PropertyChangedEventHandler?>("Handler", typeof(Offline));

    static Offline() => TargetProperty.Changed.AddClassHandler<Control>((c, _) => Hook(c));

    public static MenuTarget? GetTarget(Control c) => c.GetValue(TargetProperty);
    public static void SetTarget(Control c, MenuTarget? value) => c.SetValue(TargetProperty, value);

    private static void Hook(Control c)
    {
        if (c.GetValue(HandlerProperty) is null)
        {
            PropertyChangedEventHandler handler = (_, e) =>
            {
                if (e.PropertyName is nameof(DownloadStore.Version) or nameof(DownloadStore.Offline)) Update(c);
            };
            c.SetValue(HandlerProperty, handler);
            c.AttachedToVisualTree += (_, _) =>
            {
                if (DownloadStore.Current is { } s) s.PropertyChanged += handler;
                Update(c);
            };
            c.DetachedFromVisualTree += (_, _) =>
            {
                if (DownloadStore.Current is { } s) s.PropertyChanged -= handler;
            };
            if (c.IsAttachedToVisualTree() && DownloadStore.Current is { } store) store.PropertyChanged += handler;
        }
        Update(c);
    }

    private static void Update(Control c)
    {
        if (DownloadStore.Current is { } s && s.Missing(GetTarget(c))) c.Opacity = 0.4;
        else c.ClearValue(Visual.OpacityProperty); // a style can grey it (a playlist while tracks are dragged offline)
    }

    private static bool IsAttachedToVisualTree(this Control c) => TopLevel.GetTopLevel(c) is not null;
}

/// <summary>
/// Track rows: a 16px ↓ in the secondary colour once the track is on this computer, a 16px ring while it's
/// downloading now; nothing otherwise. Sits before the duration.
/// </summary>
public sealed class DownloadMark : Panel
{
    public static readonly StyledProperty<Guid> TrackIdProperty = AvaloniaProperty.Register<DownloadMark, Guid>(nameof(TrackId));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<DownloadMark, IBrush?>(nameof(Foreground));

    private readonly Icon _done = new() { Data = Coral.Desktop.Theme.Icons.Download, Size = 16, IsVisible = false };
    private readonly ProgressRing _busy = new() { Width = 16, Height = 16, IsVisible = false };
    private DownloadStore? _store;

    public DownloadMark()
    {
        Width = 16;
        Height = 16;
        VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center;
        Children.Add(_done);
        Children.Add(_busy);
        _busy[!ProgressRing.TrackProperty] = this.GetResourceObservable("RingTrack").ToBinding();
    }

    public Guid TrackId { get => GetValue(TrackIdProperty); set => SetValue(TrackIdProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TrackIdProperty) Update();
        if (change.Property == ForegroundProperty)
        {
            _done.Foreground = Foreground;
            _busy.Foreground = Foreground;
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _store = DownloadStore.Current;
        if (_store is not null) _store.PropertyChanged += OnStore;
        Update();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        if (_store is not null) _store.PropertyChanged -= OnStore;
        _store = null;
    }

    private void OnStore(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(DownloadStore.Version)) Update();
    }

    private void Update()
    {
        var state = _store?.TrackState(TrackId) ?? DownloadState.None;
        _done.IsVisible = state == DownloadState.Downloaded;
        _busy.IsVisible = state == DownloadState.Downloading;
        if (_busy.IsVisible) _busy.Value = _store!.FetchFraction;
        IsVisible = state != DownloadState.None;
    }
}
