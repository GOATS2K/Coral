using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

/// <summary>A card in a card row: an album, a playlist (2×2 mosaic) or an artist.</summary>
public sealed partial class CardViewModel(string title, string subtitle, Uri? cover, IReadOnlyList<Uri>? mosaic, Action open)
{
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public Uri? Cover { get; } = cover;
    public IReadOnlyList<Uri>? Mosaic { get; } = mosaic;
    public bool IsPerson { get; init; }
    /// <summary>Album cards: " · 2024" after the artist; the artist truncates, the year stays whole.</summary>
    public string? Year { get; init; }
    public bool HasYear => Year is not null;
    /// <summary>What its ··· and right-click menu is about; null has no menu.</summary>
    public MenuTarget? Target { get; init; }
    /// <summary>Album and playlist cards show the play circle and ··· on hover.</summary>
    public bool HasHoverActions => Target is AlbumTarget or PlaylistTarget;
    /// <summary>The covers the card's play circle takes its colour from.</summary>
    public IReadOnlyList<Uri> ColourSources => Mosaic is { Count: > 0 } m ? m : Cover is { } c ? [c] : [];

    /// <summary>Opening the card, or its hover Play (Search: adds it to Recent searches).</summary>
    public Action? Opened { get; set; }

    [RelayCommand]
    private void Open()
    {
        Opened?.Invoke();
        open();
    }
}

/// <summary>A 52px track row. <see cref="IsPlaying"/> follows the player.</summary>
public sealed partial class TrackRowViewModel : ObservableObject
{
    private readonly Action _play;

    public TrackRowViewModel(SimpleTrackDto track, int index, string? subtitle, Uri? cover, Action play)
    {
        Track = track;
        Index = index;
        Subtitle = subtitle;
        Cover = cover;
        _play = play;
    }

    public SimpleTrackDto Track { get; }
    /// <summary>Position in its list (0-based); the number column shows Index + 1 or the track number.</summary>
    public int Index { get; }
    public string Number { get; init; } = "";
    /// <summary>"Disc N" above a multi-disc album's first track of each disc; null otherwise.</summary>
    public string? DiscHeader { get; init; }
    public bool HasDiscHeader => DiscHeader is not null;
    /// <summary>Disc header spacing: 8 above the first disc's header, 24 above each later one.</summary>
    public Avalonia.Thickness DiscHeaderMargin => new(12, Index == 0 ? 8 : 24, 12, 0);
    public string Title => Track.Title;
    public string? Subtitle { get; }
    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);
    public Uri? Cover { get; }
    public bool HasCover => Cover is not null;
    public string Duration => ModelExtensions.Time(Track.DurationInSeconds);
    /// <summary>The queue entry this row stands for (Queue page and Up next only).</summary>
    public Guid? QueueId { get; init; }
    /// <summary>Playlist page rows: the playlist and the entry (for Remove from playlist).</summary>
    public Guid? PlaylistId { get; init; }
    public Guid? PlaylistTrackId { get; init; }

    public TrackTarget Target => new(Track, QueueId, PlaylistId, PlaylistTrackId);

    [ObservableProperty] private bool _isPlaying;
    /// <summary>A playlist row being dragged: it keeps the hover fill and its handle. On the item, so a recycled row container never carries it.</summary>
    [ObservableProperty] private bool _dragging;

    /// <summary>Offline, a track that isn't downloaded says so instead of playing (same as iOS).</summary>
    [RelayCommand]
    private void Play()
    {
        if (Services.DownloadStore.Current is { } store && store.Missing(Target)) DownloadMarks.Blocked?.Invoke(Target);
        else _play();
    }
}
