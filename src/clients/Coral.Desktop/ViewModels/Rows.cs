using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

/// <summary>A card in a card row: an album, a playlist (2×2 mosaic) or an artist.</summary>
public sealed partial class CardViewModel(string title, string subtitle, Uri? cover, IReadOnlyList<Uri>? mosaic, Action open) : ObservableObject, IInPlace<CardViewModel>
{
    private Action _open = open;
    public string Title { get; private set; } = title;
    public string Subtitle { get; private set; } = subtitle;
    public Uri? Cover { get; private set; } = cover;
    public IReadOnlyList<Uri>? Mosaic { get; private set; } = mosaic;
    public bool IsPerson { get; init; }
    /// <summary>Album cards: " · 2024" after the artist; the artist truncates, the year stays whole.</summary>
    public string? Year { get; set; }
    public bool HasYear => Year is not null;
    /// <summary>What its ··· and right-click menu is about; null has no menu.</summary>
    public MenuTarget? Target { get; set; }
    /// <summary>Album, playlist and mix cards show the play circle and ··· on hover.</summary>
    public bool HasHoverActions => Target is AlbumTarget or PlaylistTarget or TrackTarget;
    /// <summary>The covers the card's play circle takes its colour from.</summary>
    public IReadOnlyList<Uri> ColourSources => Mosaic is { Count: > 0 } m ? m : Cover is { } c ? [c] : [];

    /// <summary>Opening the card, or its hover Play (Search: adds it to Recent searches).</summary>
    public Action? Opened { get; set; }

    [RelayCommand]
    private void Open()
    {
        Opened?.Invoke();
        _open();
    }

    public bool Become(CardViewModel next)
    {
        if (IsPerson != next.IsPerson) return false;
        _open = next._open;
        Title = next.Title;
        Subtitle = next.Subtitle;
        Cover = next.Cover;
        Mosaic = InPlace.Covers(Mosaic, next.Mosaic);
        Year = next.Year;
        Target = next.Target;
        Opened = next.Opened;
        OnPropertyChanged(string.Empty);
        return true;
    }
}

/// <summary>A 52px track row. <see cref="IsPlaying"/> follows the player.</summary>
public sealed partial class TrackRowViewModel : ObservableObject, IInPlace<TrackRowViewModel>
{
    private Action _play;

    public TrackRowViewModel(SimpleTrackDto track, int index, string? subtitle, Uri? cover, Action play)
    {
        Track = track;
        Index = index;
        Subtitle = subtitle;
        Cover = cover;
        _play = play;
    }

    public SimpleTrackDto Track { get; private set; }
    /// <summary>Position in its list (0-based); the number column shows Index + 1 or the track number.</summary>
    public int Index { get; private set; }
    public string Number { get; set; } = "";
    /// <summary>"Disc N" above a multi-disc album's first track of each disc; null otherwise.</summary>
    public string? DiscHeader { get; set; }
    public bool HasDiscHeader => DiscHeader is not null;
    /// <summary>Disc header spacing: 8 above the first disc's header, 24 above each later one.</summary>
    public Avalonia.Thickness DiscHeaderMargin => new(12, Index == 0 ? 8 : 24, 12, 0);
    public string Title => Track.Title;
    public string? Subtitle { get; private set; }
    /// <summary>A playlist's or Favourites' track that isn't in Coral now: the row is greyed, says why, and can't play.</summary>
    public GonePlaylistTrackDto? GoneEntry { get; private set; }
    public bool Gone => GoneEntry is not null;
    public string? GoneText => GoneEntry is { } g ? Why(g) : null;
    private static string Why(GonePlaylistTrackDto g) => g.FileGone ? "This track’s file is gone." : "The music folder this track belongs to is gone.";

    /// <summary>A click says why, for a screen without hover.</summary>
    public static TrackRowViewModel OfGone(GonePlaylistTrackDto g, int index, ShellViewModel shell) =>
        new(g.AsTrack(), index, g.Artist, null, () => shell.ShowToast(new ToastViewModel(null, Why(g), null))) { GoneEntry = g };
    public bool HasSubtitle => !string.IsNullOrEmpty(Subtitle);
    /// <summary>The artist page's rows: the track's artists as links, when they are not the page's artist alone.</summary>
    public IReadOnlyList<ArtistLink> SubtitleLinks { get; set; } = [];
    public bool HasSubtitleLinks => SubtitleLinks.Count > 0;
    /// <summary>A mix's row: its tracklist, or making one, after the artist.</summary>
    [ObservableProperty] private ArtistLink? _mixLink;
    public Uri? Cover { get; private set; }
    public bool HasCover => Cover is not null;
    /// <summary>Empty for a Tracks row whose page hasn't loaded.</summary>
    public string Duration => Track.Id == Guid.Empty ? "" : ModelExtensions.Time(Track.DurationInSeconds);
    /// <summary>The queue entry this row stands for (Queue page and Up next only).</summary>
    public Guid? QueueId { get; set; }
    /// <summary>Playlist page rows: the playlist and the entry (for Remove from playlist).</summary>
    public Guid? PlaylistId { get; set; }
    public Guid? PlaylistTrackId { get; set; }

    /// <summary>Null for a greyed row: it has a menu of its own, and is never "not downloaded".</summary>
    public TrackTarget? Target => Gone ? null : new(Track, QueueId, PlaylistId, PlaylistTrackId);

    [ObservableProperty] private bool _isPlaying;
    /// <summary>A playlist row being dragged: it keeps the hover fill and its handle. On the item, so a recycled row container never carries it.</summary>
    [ObservableProperty] private bool _dragging;
    /// <summary>Picked with Ctrl/⌘-click or Shift-click (ShellViewModel.PickClick): the Pill fill.</summary>
    [ObservableProperty] private bool _picked;

    /// <summary>IsPlaying stays as it is: the page sets it for its rows (PlayerChanged). Picked stays while it is the same track.</summary>
    public bool Become(TrackRowViewModel next)
    {
        // A row whose page loads keeps its pick (a Shift range over rows not loaded); another track's row loses it
        if (Track.Id != Guid.Empty && next.Track.Id != Track.Id) Picked = false;
        _play = next._play;
        Track = next.Track;
        Index = next.Index;
        Subtitle = next.Subtitle;
        SubtitleLinks = next.SubtitleLinks;
        MixLink = next.MixLink;
        Cover = next.Cover;
        Number = next.Number;
        DiscHeader = next.DiscHeader;
        QueueId = next.QueueId;
        PlaylistId = next.PlaylistId;
        PlaylistTrackId = next.PlaylistTrackId;
        GoneEntry = next.GoneEntry;
        OnPropertyChanged(string.Empty);
        return true;
    }

    /// <summary>Offline, a track that isn't downloaded says so instead of playing (same as iOS).</summary>
    [RelayCommand]
    private void Play()
    {
        if (Services.DownloadStore.Current is { } store && store.Missing(Target)) DownloadMarks.Blocked?.Invoke(Target);
        else _play();
    }
}
