using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

public enum QuickKind { Track, Album, Artist, Playlist, ShowAll }

/// <summary>
/// One row of the quick search list: a 40px tile (cover, round person tile, or playlist mosaic), the title and its
/// second line. The selected row shows what Enter does ("Play" on a track, "Open" on the rest).
/// </summary>
public sealed partial class QuickRow(QuickKind kind, string title, string subtitle, Uri? cover, IReadOnlyList<Uri>? mosaic, MenuTarget? target)
    : ObservableObject
{
    public QuickKind Kind { get; } = kind;
    public string Title { get; } = title;
    public string Subtitle { get; } = subtitle;
    public Uri? Cover { get; } = cover;
    public IReadOnlyList<Uri>? Mosaic { get; } = mosaic;
    /// <summary>The offline grey (<c>c:Offline.Target</c>).</summary>
    public MenuTarget? Target { get; } = target;
    public bool IsArtist => Kind == QuickKind.Artist;
    public bool IsPlaylist => Kind == QuickKind.Playlist;
    public bool IsCover => Kind is QuickKind.Track or QuickKind.Album;
    public string Action => Kind == QuickKind.Track ? "Play" : "Open";
    public string Name => Subtitle.Length > 0 ? $"{Title}, {Subtitle}" : Title;

    [ObservableProperty] private bool _isSelected;
}

/// <summary>A group under its 13/18 600 header: Recent searches, Top result, Tracks, Albums, Artists, Playlists.</summary>
public sealed record QuickGroup(string Header, IReadOnlyList<QuickRow> Rows);

/// <summary>
/// Quick search (Ctrl+K, ⌘K on macOS): a panel in the modal layer with its own text. The empty field shows Recent
/// searches; text shows Top result, Tracks, Albums, Artists and the user's playlists, then Show all results.
/// </summary>
public sealed partial class QuickSearchViewModel(ShellViewModel shell) : ObservableObject
{
    public const string Hint = "Check the spelling, or try an artist, album or track name.";
    public const string NoServer = "Couldn’t reach the server.";

    public ShellViewModel Shell { get; } = shell;

    [ObservableProperty] private string _query = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowList), nameof(HasGroups), nameof(ShowShowAll))]
    private IReadOnlyList<QuickGroup> _groups = [];
    [ObservableProperty] private bool _loading;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowNoResults), nameof(NoResultsTitle))]
    private string? _noResultsFor;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowError))]
    private string? _error;

    /// <summary>The last row under results: opens the Search page with the text.</summary>
    public QuickRow ShowAll { get; } = new(QuickKind.ShowAll, "Show all results", "", null, null, null);

    public bool HasGroups => Groups.Count > 0;
    /// <summary>Show all results follows results only (never under Recent searches).</summary>
    public bool ShowShowAll => HasGroups && Groups[0].Header != "Recent searches";
    public bool ShowNoResults => NoResultsFor is not null;
    public string NoResultsTitle => $"No results for “{NoResultsFor}”";
    public bool ShowError => Error is not null;
    /// <summary>The hairline and the list: anything under the field row.</summary>
    public bool ShowList => HasGroups || ShowNoResults || ShowError;

    /// <summary>Every selectable row in order, Show all results last.</summary>
    public IReadOnlyList<QuickRow> Rows => ShowShowAll ? [.. Groups.SelectMany(g => g.Rows), ShowAll] : Groups.SelectMany(g => g.Rows).ToList();

    public QuickRow? Selected => Rows.FirstOrDefault(r => r.IsSelected);

    public void Select(QuickRow? row)
    {
        foreach (var r in Rows) r.IsSelected = r == row;
        OnPropertyChanged(nameof(Selected));
    }

    /// <summary>The empty field: the saved recent searches, ten at most.</summary>
    public void ShowRecent()
    {
        var rows = Shell.RecentSearches.Items.Select(RecentRow).ToList();
        Show(rows.Count > 0 ? [new QuickGroup("Recent searches", rows)] : []);
    }

    /// <summary>The rows for an answer (and the user's playlists whose name has the text). The first row is selected.</summary>
    public void ShowResult(string query, SearchResult r)
    {
        NoResultsFor = null;
        Error = null;
        var groups = new List<QuickGroup>();
        var top = r.TopResult;
        if (top is not null && TopRow(top) is { } topRow) groups.Add(new QuickGroup("Top result", [topRow]));
        var tracks = r.Tracks.Where(t => top?.Track?.Id != t.Id).Take(4).Select(TrackRow).ToList();
        if (tracks.Count > 0) groups.Add(new QuickGroup("Tracks", tracks));
        var albums = r.Albums.Where(a => top?.Album?.Id != a.Id).Take(3).Select(AlbumRow).ToList();
        if (albums.Count > 0) groups.Add(new QuickGroup("Albums", albums));
        var artists = r.Artists.Where(a => top?.Artist?.Id != a.Id).Take(3).Select(ArtistRow).ToList();
        if (artists.Count > 0) groups.Add(new QuickGroup("Artists", artists));
        var playlists = Shell.Playlists.Where(p => p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase)).Take(3)
            .Select(p => new QuickRow(QuickKind.Playlist, p.Name, ModelExtensions.Count(p.Playlist.TrackCount, "track"), null, p.Mosaic, p.Target)).ToList();
        if (playlists.Count > 0) groups.Add(new QuickGroup("Playlists", playlists));
        Show(groups);
        if (groups.Count == 0) NoResultsFor = query;
    }

    public void ShowFailure(string? message)
    {
        Show([]);
        NoResultsFor = null;
        Error = message ?? NoServer;
    }

    private void Show(IReadOnlyList<QuickGroup> groups)
    {
        Groups = groups;
        OnPropertyChanged(nameof(Rows));
        Select(Rows.FirstOrDefault());
    }

    private QuickRow? TopRow(SearchTopResult top) =>
        top.Artist is { } a ? new QuickRow(QuickKind.Artist, a.Name, "Artist", null, null, new ArtistTarget(a.Id, a.Name))
        : top.Album is { } al ? new QuickRow(QuickKind.Album, al.Name, $"Album · {al.ArtistLine()}", Shell.Art(al.Artworks), null, ShellViewModel.AlbumTarget(al))
        : top.Track is { } t ? new QuickRow(QuickKind.Track, t.Title, $"Track · {t.ArtistLine()}", Shell.AlbumArt(t.Album.Id), null, new TrackTarget(t.Simple()))
        : null;

    private QuickRow TrackRow(TrackDto t) =>
        new(QuickKind.Track, t.Title, $"{t.ArtistLine()} · {t.Album.Name}", Shell.AlbumArt(t.Album.Id), null, new TrackTarget(t.Simple()));

    private QuickRow AlbumRow(SimpleAlbumDto a) =>
        new(QuickKind.Album, a.Name, a.ReleaseYear > 0 ? $"{a.ArtistLine()} · {a.ReleaseYear}" : a.ArtistLine(), Shell.Art(a.Artworks), null, ShellViewModel.AlbumTarget(a));

    private static QuickRow ArtistRow(SimpleArtistDto a) => new(QuickKind.Artist, a.Name, "Artist", null, null, new ArtistTarget(a.Id, a.Name));

    private QuickRow RecentRow(RecentSearch item) => item.Kind switch
    {
        RecentSearchKind.Artist => new QuickRow(QuickKind.Artist, item.Title, item.Subtitle, null, null, new ArtistTarget(item.Id, item.Title)),
        RecentSearchKind.Album => new QuickRow(QuickKind.Album, item.Title, item.Subtitle, item.AlbumId is { } id ? Shell.AlbumArt(id) : null, null,
            item.Album is { } a ? ShellViewModel.AlbumTarget(a) : new AlbumTarget(item.Id, item.Title, [], null)),
        _ => new QuickRow(QuickKind.Track, item.Title, item.Subtitle, item.AlbumId is { } album ? Shell.AlbumArt(album) : null, null,
            item.Track is { } t ? new TrackTarget(t) : null),
    };

    [RelayCommand] private void TryAgain() { }
}
