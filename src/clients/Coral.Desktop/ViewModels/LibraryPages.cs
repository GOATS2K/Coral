using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.ViewModels;

/// <summary>One row of a card grid; grids are built from rows so long libraries can be virtualised.</summary>
public sealed record CardGridRow(IReadOnlyList<CardViewModel> Cards) : IInPlace<CardGridRow>
{
    public bool Become(CardGridRow next) => InPlace.Become(Cards, next.Cards);
}

/// <summary>A 64px list row with 48px art (as on iOS): title and "Artist · 2021".</summary>
public sealed partial class ListRowViewModel(string title, string subtitle, Uri? cover, Action open) : ObservableObject, IInPlace<ListRowViewModel>
{
    private Action _open = open;
    public string Title { get; private set; } = title;
    public string Subtitle { get; private set; } = subtitle;
    public Uri? Cover { get; private set; } = cover;
    public MenuTarget? Target { get; set; }

    [RelayCommand]
    private void Open() => _open();

    public bool Become(ListRowViewModel next)
    {
        _open = next._open;
        Title = next.Title;
        Subtitle = next.Subtitle;
        Cover = next.Cover;
        Target = next.Target;
        OnPropertyChanged(string.Empty);
        return true;
    }
}

/// <summary>
/// An Artists-page cell: 48px person tile, name 17/400, "N releases". The count is the server's
/// releaseCount: every album the artist is credited on, in any role, of any type, so a listed artist has at least 1.
/// </summary>
public sealed partial class ArtistCellViewModel(string name, int? releases, Action open) : ObservableObject, IInPlace<ArtistCellViewModel>
{
    private Action _open = open;
    private int? _releases = releases;
    public string Name { get; private set; } = name;
    /// <summary>"Most releases" sorts by it; null from a server older than 5e43ad8.</summary>
    public int ReleaseCount => _releases ?? 0;
    public string Albums => ModelExtensions.Count(ReleaseCount, "release");
    /// <summary>Only a server without the count leaves the name alone.</summary>
    public bool HasAlbums => _releases is not null;
    public Guid? Id { get; set; }
    /// <summary>Offline: greyed when none of the artist's music is on this computer.</summary>
    public MenuTarget? Target => Id is { } id ? new ArtistTarget(id, Name) : null;

    [RelayCommand]
    private void Open() => _open();

    public bool Become(ArtistCellViewModel next)
    {
        _open = next._open;
        _releases = next._releases;
        Name = next.Name;
        Id = next.Id;
        OnPropertyChanged(string.Empty);
        return true;
    }
}

public sealed record ArtistCellRow(IReadOnlyList<ArtistCellViewModel> Cells) : IInPlace<ArtistCellRow>
{
    public bool Become(ArtistCellRow next) => InPlace.Become(Cells, next.Cells);
}

internal static class Grid
{
    public static List<CardGridRow> Rows(IEnumerable<CardViewModel> cards, int columns) =>
        cards.Chunk(Math.Max(1, columns)).Select(c => new CardGridRow(c)).ToList();

    public static readonly StringComparer Text = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
}

// MARK: Playlist

/// <summary>Playlist: like the album page; 2×2 mosaic header, "Playlist · N tracks · M min", rows with 40px art.</summary>
public sealed partial class PlaylistPageViewModel : PageViewModel
{
    public override bool HasSkeleton => true;
    public PlaylistPageViewModel(ShellViewModel shell, Guid id, string name) : base(shell)
    {
        Id = id;
        _title = name;
        Shell.Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(Player.Paused) or nameof(Player.Context)) OnPropertyChanged(nameof(ShowsPause));
        };
        Shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(ShellViewModel.Offline)) return;
            ShownChanged();
            // Back online on a page that never got its list: ask now.
            if (!Shell.Offline && !_recommendationsAsked && _tracks.Count > 0) Extras = FetchRecommendations();
        };
    }

    /// <summary>Its own sidebar row lights instead of Playlists (Web design, the most specific row).</summary>
    public override NavSection Section => NavSection.None;
    public override Uri? LightingCover => _tracks.FirstOrDefault() is { } t ? Shell.AlbumArt(t.Album.Id, "Medium") : null;

    public Guid Id { get; }
    [ObservableProperty] private string _title;
    private string _details = "";
    /// <summary>Offline: "Playlist · N of M tracks downloaded".</summary>
    public string Details => Download is { Offline: true } d
        ? $"Playlist · {d.LocalCount} of {ModelExtensions.Count(_tracks.Count, "track")} downloaded"
        : _details;
    [ObservableProperty] private IReadOnlyList<Uri> _mosaic = [];
    public ObservableCollection<TrackRowViewModel> Tracks { get; } = [];
    private List<SimpleTrackDto> _tracks = [];

    /// <summary>The download circle and the page's offline state; null in embedded mode.</summary>
    public PageDownload? Download { get; private set; }

    private PlaybackContext Ctx => new(PlaybackContextKind.Playlist, Id);
    public bool IsContext => Shell.Player.Context == Ctx;
    public bool ShowsPause => IsContext && !Shell.Player.Paused;

    public override bool ShowsLibrary => true;

    /// <summary>Not under a row being dragged, or before the last move is saved.</summary>
    protected override bool CanRefresh => _saving.IsCompleted && !Tracks.Any(t => t.Dragging);

    protected override async Task Load()
    {
        Show(await Api.Playlist(Id));
        // The tracks are the page; More like this arrives when it does. Fetched once per visit: a reload after
        // a change elsewhere keeps the list and its ✓ rows. Refresh asks again.
        if (!_recommendationsAsked && _tracks.Count > 0 && !Shell.Offline) Extras = FetchRecommendations();
        else ShownChanged();
    }

    /// <summary>The header and the track rows, from the playlist as the server sent it (a load or an add).</summary>
    private void Show(PlaylistDto p)
    {
        Title = p.Name;
        // An empty playlist shows no length.
        _details = $"Playlist · {ModelExtensions.Count(p.TrackCount, "track")}" + (p.TrackCount > 0 ? $" · {ModelExtensions.Length(p.DurationInSeconds)}" : "");
        if (Shell.HasDownloads && Download is null)
        {
            Download = new PageDownload(Shell.Downloads, Services.DownloadScope.Playlist, Id, () => _ = DownloadThis(), () => _tracks)
            {
                OfflineClick = Shell.ShowOfflineDownload,
            };
            Download.Changed += () => OnPropertyChanged(nameof(Details));
            OnPropertyChanged(nameof(Download));
        }
        Mosaic = InPlace.Covers(Mosaic, Shell.Mosaic(p.Artworks))!;
        _saved = p.Tracks.OrderBy(t => t.Position).ToList();
        ShowEntries(_saved);
    }

    /// <summary>The rows, in this order of entries. A row plays from its place at the time of the click.</summary>
    private void ShowEntries(IReadOnlyList<PlaylistTrackDto> entries)
    {
        _entries = entries.ToList();
        _tracks = _entries.Select(t => t.Track).ToList();
        Tracks.ShowInstead(_entries.Select((e, i) => new TrackRowViewModel(e.Track, i, e.Track.ArtistLine(), Shell.AlbumArt(e.Track.Album.Id),
            () => Shell.Play(_tracks, Math.Max(0, _entries.FindIndex(x => x.Id == e.Id)), Ctx, Id))
        {
            PlaylistId = Id,
            PlaylistTrackId = e.Id,
        }).ToList());
        Download?.Refresh();
        OnPropertyChanged(nameof(Details));
        Relight();
        PlayerChanged();
    }

    // MARK: Reorder

    /// <summary>The entries as shown (the order the user made).</summary>
    private List<PlaylistTrackDto> _entries = [];
    /// <summary>The entries in the order the server last sent.</summary>
    private List<PlaylistTrackDto> _saved = [];
    /// <summary>The last move sent; each move waits for the one before, so the server gets them in order.</summary>
    private Task _saving = Task.CompletedTask;
    /// <summary>Bumped by each move. A failed save drops the moves up to <see cref="_dropped"/>.</summary>
    private int _moveVersion;
    private int _dropped;

    /// <summary>Reordering needs the server. Offline it says so (the toast) and answers false.</summary>
    public bool TryReorder()
    {
        if (!Shell.Offline) return true;
        Shell.ShowOfflinePlaylistChange();
        return false;
    }

    /// <summary>
    /// Moves the row at <paramref name="from"/> to the 0-based place <paramref name="to"/>: at once on screen, then on
    /// the server (the entry's own id, so the right copy of a track that is here twice moves). The queue stays as it
    /// is, as on iOS. A failed save puts back the order the server last sent and shows "Couldn’t move &lt;title&gt;".
    /// </summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= _entries.Count) return;
        to = Math.Clamp(to, 0, _entries.Count - 1);
        if (from == to || !TryReorder()) return;
        var entry = _entries[from];
        _entries.RemoveAt(from);
        _entries.Insert(to, entry);
        _tracks = _entries.Select(e => e.Track).ToList();
        Tracks.Move(from, to);
        PlayerChanged();
        if (from == 0 || to == 0) Relight(); // the wash takes the first cover's hue
        _saving = Save(_saving, entry, to, ++_moveVersion);
    }

    /// <summary>All moves sent so far have finished (tests).</summary>
    public Task Saved => _saving;

    private async Task Save(Task before, PlaylistTrackDto entry, int to, int version)
    {
        await before; // never throws: each save catches its own failure
        if (version <= _dropped) return;
        try
        {
            var p = await Api.MovePlaylistTrack(Id, entry.Id, to);
            _saved = p.Tracks.OrderBy(t => t.Position).ToList();
            // The newest answer: show the server's order only when it differs from the screen.
            if (version != _moveVersion) return;
            if (!_saved.Select(e => e.Id).SequenceEqual(_entries.Select(e => e.Id))) ShowEntries(_saved);
            // The mosaic shows the first covers, and the change puts the playlist first in the sidebar.
            Mosaic = Shell.Mosaic(p.Artworks);
            await Shell.LoadSidebar();
        }
        catch (CoralApiException e)
        {
            _dropped = _moveVersion;
            ShowEntries(_saved);
            Shell.Failed(e);
            Shell.ShowToast(new ToastViewModel(Shell.AlbumArt(entry.Track.Album.Id), $"Couldn’t move {entry.Track.Title}", null));
        }
    }

    // MARK: More like this

    /// <summary>The server sends up to 50; Show more adds 10 at a time up to that.</summary>
    public const int RecommendationsMax = 50;
    private const int RecommendationsStep = 10;

    private List<PlaylistRecommendationViewModel> _recommendations = [];
    private int _recommendationsShown = RecommendationsStep;
    private bool _recommendationsAsked;
    private int _recommendationsFetch;

    /// <summary>The rows on screen: the first <see cref="RecommendationsStep"/>, plus 10 per Show more.</summary>
    public ObservableCollection<PlaylistRecommendationViewModel> MoreLikeThis { get; } = [];
    /// <summary>The server answered. Until then (and after a failed request) the section stays hidden.</summary>
    [ObservableProperty] private bool _recommendationsLoaded;

    /// <summary>The section: once loaded, for a playlist with tracks, online only (it needs the server).</summary>
    public bool ShowRecommendations => RecommendationsLoaded && _tracks.Count > 0 && !Shell.Offline;
    public bool HasMoreLikeThis => MoreLikeThis.Count > 0;
    /// <summary>"Coral hasn’t analysed these tracks yet." (iOS copy).</summary>
    public bool NoMoreLikeThis => ShowRecommendations && _recommendations.Count == 0;
    public bool CanShowMore => _recommendations.Count > _recommendationsShown && _recommendationsShown < RecommendationsMax;

    partial void OnRecommendationsLoadedChanged(bool value) => ShownChanged();

    private async Task FetchRecommendations()
    {
        _recommendationsAsked = true;
        var fetch = ++_recommendationsFetch;
        try
        {
            var tracks = await Api.RecommendationsForPlaylist(Id);
            if (fetch != _recommendationsFetch) return;
            _recommendations = tracks.Take(RecommendationsMax).Select(Recommendation).ToList();
            _recommendationsShown = RecommendationsStep;
            RecommendationsLoaded = true;
            RefreshMoreLikeThis();
        }
        catch (CoralApiException e)
        {
            if (fetch != _recommendationsFetch) return;
            Console.Error.WriteLine($"[Coral] playlist recommendations: {e.Message}");
            _recommendationsAsked = false;
            RecommendationsLoaded = false;
        }
    }

    /// <summary>
    /// A row: plays that one track as a new queue, as iOS's playlist page does, named after the playlist for other
    /// devices (hub context Other). Its play is logged as a suggestion for this playlist. + adds it here.
    /// </summary>
    private PlaylistRecommendationViewModel Recommendation(SimpleTrackDto t) =>
        new(new TrackRowViewModel(t, 0, t.ArtistLine(), Shell.AlbumArt(t.Album.Id),
            () => Shell.Player.Play([new QueueItem(t, null, SeedPlaylist: Id)], 0, new PlaybackContext(PlaybackContextKind.Other, Guid.Empty, Title))),
            AddRecommendation);

    private void RefreshMoreLikeThis()
    {
        MoreLikeThis.Clear();
        foreach (var r in _recommendations.Take(_recommendationsShown)) MoreLikeThis.Add(r);
        PlayerChanged();
        ShownChanged();
    }

    private void ShownChanged()
    {
        OnPropertyChanged(nameof(ShowRecommendations));
        OnPropertyChanged(nameof(HasMoreLikeThis));
        OnPropertyChanged(nameof(NoMoreLikeThis));
        OnPropertyChanged(nameof(CanShowMore));
    }

    /// <summary>A track hidden from recommendations leaves the list at once.</summary>
    public void DropRecommendation(Guid trackId)
    {
        if (_recommendations.RemoveAll(r => r.Track.Id == trackId) > 0) RefreshMoreLikeThis();
    }

    [RelayCommand]
    private void ShowMore()
    {
        _recommendationsShown = Math.Min(_recommendationsShown + RecommendationsStep, RecommendationsMax);
        RefreshMoreLikeThis();
    }

    /// <summary>The refresh circle ("New recommendations"): asks again; ✓ rows go and the list is back to 10.</summary>
    [RelayCommand]
    private Task RefreshRecommendations() => Extras = FetchRecommendations();

    /// <summary>+: into this playlist. The row turns ✓ at once and the page shows the playlist the server returns.</summary>
    private async Task AddRecommendation(PlaylistRecommendationViewModel row)
    {
        if (row.Added) return;
        row.Added = true;
        await Shell.Guarded(async () =>
        {
            Show(await Api.AddToPlaylist(Id, [row.Track.Id]));
            ShownChanged();
            await Shell.LoadSidebar();
        }, () => row.Added = false);
    }

    private async Task DownloadThis() => Shell.DownloadPlaylist(await Api.Playlist(Id));

    /// <summary>Offline with nothing here downloaded: Play and Shuffle (dimmed) say so instead.</summary>
    private bool NothingToPlay()
    {
        if (Download is not { CanPlay: false }) return false;
        Shell.ShowNothingDownloaded();
        return true;
    }

    [RelayCommand]
    private void PlayOrPause()
    {
        if (NothingToPlay()) return;
        if (IsContext) Shell.Player.Toggle();
        else if (_tracks.Count > 0)
        {
            Shell.Player.Shuffle = false;
            Shell.Play(_tracks, 0, Ctx, Id);
        }
    }

    [RelayCommand]
    private void ShufflePlay()
    {
        if (!NothingToPlay()) Shell.Player.ShufflePlay(_tracks.Select(t => new QueueItem(t, null, Playlist: Id)).ToList(), Ctx);
    }

    public override void PlayerChanged()
    {
        var current = Shell.Player.Current?.Track.Id;
        foreach (var row in Tracks) row.IsPlaying = IsContext && row.Track.Id == current;
        foreach (var r in MoreLikeThis) r.Row.IsPlaying = r.Track.Id == current;
        OnPropertyChanged(nameof(ShowsPause));
    }
}

/// <summary>A More like this row on the playlist page: the track row plus its + circle (✓ once added).</summary>
public sealed partial class PlaylistRecommendationViewModel(TrackRowViewModel row, Func<PlaylistRecommendationViewModel, Task> add) : ObservableObject
{
    public TrackRowViewModel Row { get; } = row;
    public SimpleTrackDto Track => Row.Track;

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(AddLabel))] private bool _added;

    public string AddLabel => Added ? $"{Track.Title} added" : $"Add {Track.Title} to this playlist";

    [RelayCommand]
    private Task Add() => add(this);
}

// MARK: Favourites

public enum FavouritesTab { Tracks, Albums, Artists }

/// <summary>Favourites: no art header; pills Tracks / Albums / Artists with Play and Shuffle on the same row.</summary>
public sealed partial class FavouritesPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Favourites";
    public override NavSection Section => NavSection.Favourites;
    public override bool HasWash => false;

    [ObservableProperty] private FavouritesTab _tab = FavouritesTab.Tracks;
    public ObservableCollection<TrackRowViewModel> Tracks { get; } = [];
    public ObservableCollection<CardGridRow> AlbumRows { get; } = [];
    public ObservableCollection<ArtistCellRow> ArtistRows { get; } = [];
    private List<SimpleTrackDto> _tracks = [];
    private List<CardViewModel> _albums = [];
    private List<ArtistCellViewModel> _artists = [];

    public bool OnTracks => Tab == FavouritesTab.Tracks;
    public bool OnAlbums => Tab == FavouritesTab.Albums;
    public bool OnArtists => Tab == FavouritesTab.Artists;
    public bool CanPlay => _tracks.Count > 0;

    /// <summary>An empty tab keeps the pills, hides Play and Shuffle, and says how to fill it.</summary>
    public bool TabEmpty => IsLoaded && Tab switch
    {
        FavouritesTab.Albums => _albums.Count == 0,
        FavouritesTab.Artists => _artists.Count == 0,
        _ => _tracks.Count == 0,
    };
    public bool ShowPlay => !TabEmpty && CanPlay;
    public string EmptyLine => Tab switch
    {
        FavouritesTab.Albums => "No favourite albums yet. Click ♡ on any album.",
        FavouritesTab.Artists => "No favourite artists yet. Click ♡ on any artist.",
        _ => "No favourite tracks yet. Click ♡ in the player, on Now playing or in any track’s ··· menu.",
    };
    private bool IsLoaded { get; set; }

    partial void OnTabChanged(FavouritesTab value)
    {
        OnPropertyChanged(nameof(OnTracks));
        OnPropertyChanged(nameof(OnAlbums));
        OnPropertyChanged(nameof(OnArtists));
        OnPropertyChanged(nameof(TabEmpty));
        OnPropertyChanged(nameof(ShowPlay));
        OnPropertyChanged(nameof(EmptyLine));
    }

    [RelayCommand] private void SetTab(FavouritesTab tab) => Tab = tab;

    public override bool ShowsLibrary => true;

    protected override async Task Load()
    {
        var tracks = Api.FavoriteTracks();
        var albums = Api.FavoriteAlbums();
        var artists = Api.FavoriteArtists();
        await Task.WhenAll(tracks, albums, artists);
        _tracks = tracks.Result.Tracks.OrderBy(t => t.Position).Select(t => t.Track).ToList();
        Tracks.ShowInstead(_tracks.Select((t, i) => new TrackRowViewModel(t, i, t.ArtistLine(), Shell.AlbumArt(t.Album.Id),
            () => Shell.Play(_tracks, i, new PlaybackContext(PlaybackContextKind.Favourites, Guid.Empty)))).ToList());
        _albums = albums.Result.Select(a => Shell.AlbumCard(a)).ToList();
        _artists = artists.Result.Select(Shell.ArtistCell).ToList();
        IsLoaded = true;
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(TabEmpty));
        OnPropertyChanged(nameof(ShowPlay));
        Resort();
        PlayerChanged();
    }

    public override void Resort()
    {
        AlbumRows.ShowInstead(Grid.Rows(_albums, Shell.CardColumns));
        ArtistRows.ShowInstead(_artists.Chunk(4).Select(r => new ArtistCellRow(r)).ToList());
    }

    [RelayCommand]
    private void Play()
    {
        if (_tracks.Count == 0) return;
        Shell.Player.Shuffle = false;
        Shell.Play(_tracks, 0, new PlaybackContext(PlaybackContextKind.Favourites, Guid.Empty));
    }

    [RelayCommand]
    private void ShufflePlay() => Shell.Player.ShufflePlay(_tracks.Select(t => new QueueItem(t, null)).ToList(), new PlaybackContext(PlaybackContextKind.Favourites, Guid.Empty));

    public override void PlayerChanged()
    {
        var current = Shell.Player.Current?.Track.Id;
        foreach (var row in Tracks) row.IsPlaying = row.Track.Id == current;
    }
}

// MARK: Recently played

/// <summary>
/// Recently played: card grids grouped Today, Yesterday, Earlier this week, Earlier this month, then one group
/// per month ("November", "November 2025" outside this year). Playlists show their mosaic and "Playlist".
/// </summary>
public sealed partial class RecentlyPlayedPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Recently played";
    public override NavSection Section => NavSection.RecentlyPlayed;
    public override bool HasWash => false;
    public ObservableCollection<CardSection> Groups { get; } = [];

    public override bool ShowsLibrary => true;

    protected override async Task Load()
    {
        var recent = await Api.RecentlyPlayed(100);
        var now = DateTime.Now;
        Groups.ShowInstead(recent.OrderByDescending(r => r.LastPlayedAt).GroupBy(r => Group(r.LastPlayedAt.LocalDateTime, now))
            .Select(g => new CardSection(g.Key, g.Select(Card).ToList())).ToList());
    }

    private CardViewModel Card(RecentlyPlayedDto r) => r.Kind == RecentlyPlayedKind.Playlist
        ? new CardViewModel(r.Name, "Playlist", null, Shell.Mosaic(r.Artworks), () => Shell.OpenPlaylist(r.Id, r.Name)) { Target = new PlaylistTarget(r.Id, r.Name) }
        : new CardViewModel(r.Name, r.Subtitle, Shell.Art(r.Artworks.FirstOrDefault()) ?? Shell.AlbumArt(r.Id, "Medium"), null, () => Shell.OpenAlbum(r.Id))
        {
            Target = new AlbumTarget(r.Id, r.Name, [], r.Artworks.FirstOrDefault()),
        };

    /// <summary>The group a play falls in, counted in local days; weeks start on Monday.</summary>
    internal static string Group(DateTime played, DateTime now)
    {
        var today = now.Date;
        var day = played.Date;
        if (day >= today) return "Today";
        if (day == today.AddDays(-1)) return "Yesterday";
        var weekStart = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        if (day >= weekStart) return "Earlier this week";
        if (day.Year == today.Year && day.Month == today.Month) return "Earlier this month";
        var month = CultureInfo.CurrentCulture.DateTimeFormat.GetMonthName(day.Month);
        return day.Year == today.Year ? month : $"{month} {day.Year}";
    }
}

// MARK: Tracks

/// <summary>Tracks: count line, "Find in tracks" (320px) beside Play and Shuffle; sort Title / Artist / Album.</summary>
/// <summary>
/// Tracks: the server sorts and finds, 200 rows at a time. The list has a row for every track from the start (so the
/// scroll bar is the whole library's); a page loads when one of its rows is shown. Offline: the downloaded tracks.
/// </summary>
public sealed partial class TracksPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public const int PageSize = 200;
    private static readonly PlaybackContext Ctx = new(PlaybackContextKind.Tracks, Guid.Empty);

    /// <summary>A row whose page hasn't loaded yet.</summary>
    private static readonly SimpleTrackDto Unloaded = new()
    {
        Id = Guid.Empty, Title = "", DurationInSeconds = 0, TrackNumber = 0, DiscNumber = 0, Artists = [], Genres = [], Favorited = false,
        Album = new SimpleTrackAlbumDto { Id = Guid.Empty, Name = "" }, Format = new AudioFormatDto { SampleRate = 0, Bitrate = 0 },
    };

    public override string Heading => "Tracks";
    // The sidebar's Tracks row. The tablet rail has no Tracks item, so there nothing is lit.
    public override NavSection Section => NavSection.Tracks;
    public override bool HasWash => false;
    public override IReadOnlyList<string> SortOrders => ["Title", "Artist", "Album"];

    [ObservableProperty] private string _find = "";
    [ObservableProperty] private string _countLine = "";
    public ObservableCollection<TrackRowViewModel> Tracks { get; } = [];

    /// <summary>The list's tracks by row; null where the page hasn't loaded.</summary>
    private SimpleTrackDto?[] _rows = [];
    private readonly HashSet<int> _asked = [];
    /// <summary>Offline: the downloaded tracks shown, else null.</summary>
    private List<SimpleTrackDto>? _offline;
    private TrackSort _sort;
    private string _query = "";
    /// <summary>Counts the loads: a page that comes back for an older sort or Find is dropped.</summary>
    private int _generation;
    private int _findVersion;

    public override bool ShowsLibrary => true;
    protected override TimeSpan FreshFor => WholeLibraryFreshFor;

    private TrackSort SortNow => CurrentSort switch { "Artist" => TrackSort.Artist, "Album" => TrackSort.Album, _ => TrackSort.Title };

    partial void OnFindChanged(string value) => _ = FindLater(value);

    /// <summary>Find asks the server once typing stops for 250 ms.</summary>
    private async Task FindLater(string value)
    {
        var version = ++_findVersion;
        if (_offline is null) await Task.Delay(250);
        if (version != _findVersion) return;
        _query = value.Trim();
        await Requery();
    }

    public override void Resort() => _ = Requery();

    /// <summary>The rows don't depend on the window's width.</summary>
    public override void ColumnsChanged() { }

    private async Task Requery()
    {
        try
        {
            await Load();
        }
        catch (CoralApiException e)
        {
            Shell.Failed(e);
        }
    }

    protected override async Task Load()
    {
        var gen = ++_generation;
        if (Shell.Offline)
        {
            ShowOffline();
            return;
        }
        var sort = SortNow;
        var query = _query;
        // Another sort or Find puts other tracks at the picked rows
        Shell.ClearPick();
        var first = await Api.TrackPage(sort, query, 0, PageSize);
        if (gen != _generation) return;
        _offline = null;
        _sort = sort;
        _rows = new SimpleTrackDto?[first.Total];
        _asked.Clear();
        _asked.Add(0);
        for (var i = 0; i < first.Tracks.Count && i < _rows.Length; i++) _rows[i] = first.Tracks[i];
        if (query.Length == 0) CountLine = ModelExtensions.Count(first.Total, "track");
        Tracks.ShowInstead(_rows.Select((t, i) => Row(t ?? Unloaded, i)).ToList());
        PlayerChanged();
    }

    /// <summary>
    /// The tracks at these rows of the list, in its order, also rows not loaded. <paramref name="limit"/> (the queue's
    /// 500): the first ones as whole tracks, loaded by page. No limit (Add to playlist, Edit tags, which need only the
    /// ids): loaded rows as they are and the others by id, from GET /api/tracks/ids.
    /// </summary>
    public async Task<IReadOnlyList<SimpleTrackDto>> PickedTracks(IReadOnlyList<int> indexes, int? limit)
    {
        var wanted = indexes.Where(i => i >= 0 && i < _rows.Length).Order().Take(limit ?? int.MaxValue).ToList();
        var result = new SimpleTrackDto?[wanted.Count];
        // Runs of rows next to each other that haven't loaded: one call each
        var runs = new List<(int Start, int Count, int At)>();
        for (var k = 0; k < wanted.Count; k++)
        {
            if (_rows[wanted[k]] is { } loaded) { result[k] = loaded; continue; }
            if (runs.Count > 0 && runs[^1].Start + runs[^1].Count == wanted[k] && runs[^1].At + runs[^1].Count == k)
                runs[^1] = (runs[^1].Start, runs[^1].Count + 1, runs[^1].At);
            else
                runs.Add((wanted[k], 1, k));
        }
        foreach (var (start, count, at) in runs)
        {
            if (limit is null)
            {
                var ids = await Api.TrackIds(_sort, _query, start, count);
                for (var j = 0; j < ids.Count && j < count; j++) result[at + j] = Unloaded with { Id = ids[j] };
            }
            else
            {
                for (var done = 0; done < count; done += 600)
                {
                    var page = await Api.TrackPage(_sort, _query, start + done, Math.Min(600, count - done));
                    for (var j = 0; j < page.Tracks.Count; j++) result[at + done + j] = page.Tracks[j];
                }
            }
        }
        return result.OfType<SimpleTrackDto>().ToList();
    }

    /// <summary>A row was shown: load its page if it hasn't loaded.</summary>
    public void Shown(int index)
    {
        if (_offline is not null || index < 0 || index >= _rows.Length || _rows[index] is not null) return;
        var page = index / PageSize;
        if (_asked.Add(page)) _ = LoadPage(page, _generation);
    }

    private async Task LoadPage(int page, int gen)
    {
        try
        {
            var r = await Api.TrackPage(_sort, _query, page * PageSize, PageSize);
            if (gen != _generation) return;
            var current = Shell.Player.Current?.Track.Id;
            for (var j = 0; j < r.Tracks.Count; j++)
            {
                var i = page * PageSize + j;
                if (i >= _rows.Length) break;
                _rows[i] = r.Tracks[j];
                Tracks[i].Become(Row(r.Tracks[j], i));
                Tracks[i].IsPlaying = r.Tracks[j].Id == current;
            }
        }
        catch (CoralApiException e)
        {
            // Shown again, it asks again.
            if (gen == _generation) _asked.Remove(page);
            Console.Error.WriteLine($"[Coral] Tracks page {page}: {e.Message}");
        }
    }

    private TrackRowViewModel Row(SimpleTrackDto t, int i) =>
        new(t, i, t == Unloaded ? "" : t.ArtistLine(), t == Unloaded ? null : Shell.AlbumArt(t.Album.Id), () => PlayFrom(i));

    /// <summary>Offline: the downloaded tracks, found and sorted here (they are few).</summary>
    private void ShowOffline()
    {
        var q = _query;
        IEnumerable<SimpleTrackDto> list = Shell.Downloads.LocalTracks();
        if (q.Length > 0)
            list = list.Where(t => t.Title.Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                   || t.ArtistLine().Contains(q, StringComparison.CurrentCultureIgnoreCase)
                                   || t.Album.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase));
        list = CurrentSort switch
        {
            "Artist" => list.OrderBy(t => t.ArtistLine(), Grid.Text).ThenBy(t => t.Title, Grid.Text),
            "Album" => list.OrderBy(t => t.Album.Name, Grid.Text).ThenBy(t => t.Title, Grid.Text),
            _ => list.OrderBy(t => t.Title, Grid.Text),
        };
        _offline = list.ToList();
        _rows = _offline.ToArray<SimpleTrackDto?>();
        if (q.Length == 0) CountLine = ModelExtensions.Count(_offline.Count, "track");
        Tracks.ShowInstead(_offline.Select((t, i) => Row(t, i)).ToList());
        PlayerChanged();
    }

    /// <summary>This row and the next 500 of the list, in its sort and Find, and up to 100 rows before it for Previous.</summary>
    private void PlayFrom(int index)
    {
        if (_offline is { } offline)
        {
            Shell.Play(offline, index, Ctx);
            return;
        }
        var sort = _sort;
        var query = _query;
        var from = Math.Max(0, index - QueueBefore);
        _ = PlayFromServer(async () => (await Api.TrackPage(sort, query, from, index - from + QueueMax)).Tracks,
            index - from, shuffleOff: false);
    }

    /// <summary>The queue holds at most this many tracks from Tracks on, loaded in one request.</summary>
    public const int QueueMax = 500;

    /// <summary>And up to this many before the clicked row.</summary>
    public const int QueueBefore = 100;

    private int _plays;

    /// <summary>
    /// Plays what the server answers from start. Another play started while it loads wins: a later click here counts up, and any
    /// other play replaces the queue's first entry. Then this answer is dropped.
    /// </summary>
    private async Task PlayFromServer(Func<Task<IReadOnlyList<SimpleTrackDto>>> load, int start, bool shuffleOff)
    {
        var n = ++_plays;
        var before = Shell.Player.Queue.FirstOrDefault()?.Id;
        try
        {
            var tracks = await load();
            if (tracks.Count == 0 || n != _plays || Shell.Player.Queue.FirstOrDefault()?.Id != before) return;
            if (shuffleOff) Shell.Player.Shuffle = false;
            Shell.Play(tracks, start, Ctx);
        }
        catch (CoralApiException e)
        {
            Shell.Failed(e);
        }
    }

    [RelayCommand]
    private void Play()
    {
        if (_rows.Length == 0) return;
        Shell.Player.Shuffle = false;
        PlayFrom(0);
    }

    /// <summary>Random tracks. Empty Find: no tracks over 20 minutes and no hidden tracks.</summary>
    [RelayCommand]
    private async Task ShufflePlay()
    {
        if (_offline is { } offline)
        {
            var list = offline;
            if (_query.Length == 0)
            {
                var hidden = await HiddenIds();
                list = offline.Where(t => t.DurationInSeconds <= 20 * 60 && !hidden.Contains(t.Id)).ToList();
            }
            Shell.Player.ShufflePlay(list.Select(t => new QueueItem(t, null)).ToList(), Ctx);
            return;
        }
        // Random tracks for the Find text the shown list is for (typing waits 250 ms).
        var query = _query;
        await PlayFromServer(() => Api.Shuffle(query, QueueMax), 0, shuffleOff: true);
    }

    /// <summary>The hidden tracks as last read (offline, from the cache); none when there is no copy.</summary>
    private async Task<HashSet<Guid>> HiddenIds()
    {
        try
        {
            return (await Api.ExcludedTracks()).Select(e => e.Track.Id).ToHashSet();
        }
        catch (CoralApiException)
        {
            return [];
        }
    }

    public override void PlayerChanged()
    {
        var current = Shell.Player.Current?.Track.Id;
        foreach (var row in Tracks) row.IsPlaying = row.Track.Id == current && current != Guid.Empty;
    }
}

// MARK: Artists

/// <summary>Artists: a 4-column grid of 64px cells; sort Name / Most releases.</summary>
public sealed partial class ArtistsPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Artists";
    public override NavSection Section => NavSection.Artists;
    public override bool HasWash => false;
    public override IReadOnlyList<string> SortOrders => ["Name", "Most releases"];
    /// <summary>Most albums became Most releases; whoever picked it keeps it.</summary>
    protected override IReadOnlyDictionary<string, string> RenamedSorts { get; } = new Dictionary<string, string> { ["Most albums"] = "Most releases" };
    public override string? FilterKey => "Artists";
    public ObservableCollection<ArtistCellRow> Rows { get; } = [];
    private List<ArtistCellViewModel> _cells = [];

    public override bool ShowsLibrary => true;
    protected override TimeSpan FreshFor => WholeLibraryFreshFor;

    protected override async Task Load()
    {
        var artists = new List<ArtistListItemDto>();
        while (true)
        {
            var page = await Api.Artists(1000, artists.Count);
            artists.AddRange(page.Data);
            if (page.Data.Count == 0 || artists.Count >= page.TotalRecords) break;
        }
        _cells = artists.Select(Shell.ArtistCell).ToList();
        Resort();
    }

    public override void Resort()
    {
        var sorted = Sorted(_cells.Where(c => Shows(c.Target)), CurrentSort);
        Rows.ShowInstead(sorted.Chunk(4).Select(r => new ArtistCellRow(r)).ToList());
        FilterResult(Rows.Count, _cells.Count, "artists");
    }

    /// <summary>Most releases: the most first, ties by name; otherwise by name.</summary>
    internal static IEnumerable<ArtistCellViewModel> Sorted(IEnumerable<ArtistCellViewModel> cells, string? sort) => sort == "Most releases"
        ? cells.OrderByDescending(c => c.ReleaseCount).ThenBy(c => c.Name, Grid.Text)
        : cells.OrderBy(c => c.Name, Grid.Text);
}

// MARK: Albums

/// <summary>Albums: the 6-column card grid (row gap 28) or the list; sort Recently added / Title / Artist / Year.</summary>
public sealed partial class AlbumsPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Albums";
    public override NavSection Section => NavSection.Albums;
    public override bool HasWash => false;
    public override IReadOnlyList<string> SortOrders => ["Recently added", "Title", "Artist", "Year"];
    public override string? FilterKey => "Albums";
    public override bool HasViewSwitch => true;
    public ObservableCollection<CardGridRow> GridRows { get; } = [];
    public ObservableCollection<ListRowViewModel> ListRows { get; } = [];
    private IReadOnlyList<SimpleAlbumDto> _albums = [];

    public override bool ShowsLibrary => true;
    protected override TimeSpan FreshFor => WholeLibraryFreshFor;

    protected override async Task Load()
    {
        _albums = await Api.AllAlbums();
        Resort();
    }

    internal static IEnumerable<SimpleAlbumDto> Sorted(IEnumerable<SimpleAlbumDto> albums, string sort) => sort switch
    {
        "Title" => albums.OrderBy(a => a.Name, Grid.Text),
        "Artist" => albums.OrderBy(a => a.ArtistLine(), Grid.Text).ThenNewestFirst().ThenBy(a => a.Name, Grid.Text),
        "Year" => albums.NewestFirst().ThenBy(a => a.Name, Grid.Text),
        _ => albums.OrderByDescending(a => a.CreatedAt),
    };

    public override void Resort()
    {
        var sorted = Sorted(_albums, CurrentSort).Where(a => Shows(new AlbumTarget(a.Id, a.Name, a.Artists, null))).ToList();
        GridRows.ShowInstead(ListView ? [] : Grid.Rows(sorted.Select(a => Shell.AlbumCard(a)), Shell.CardColumns));
        ListRows.ShowInstead(ListView ? sorted.Select(Row).ToList() : []);
        FilterResult(sorted.Count, _albums.Count, "albums");
    }

    private ListRowViewModel Row(SimpleAlbumDto a) =>
        new(a.Name, a.ArtistAndYear(), Shell.Art(a.Artworks), () => Shell.OpenAlbum(a.Id))
        {
            Target = ShellViewModel.AlbumTarget(a),
        };
}

// MARK: Discography

/// <summary>An artist's releases of one kind ("EPs", "Featured in"...).</summary>
public sealed record ReleaseGroup(string Title, IReadOnlyList<SimpleAlbumDto> Albums);

/// <summary>A Discography section ("Albums", "EPs"...): its cards as grid rows, or its list rows; no heading when filtered.</summary>
public sealed record DiscographySection(string Title, bool ShowTitle, IReadOnlyList<CardGridRow> GridRows, IReadOnlyList<ListRowViewModel> ListRows)
    : IInPlace<DiscographySection>
{
    // Grid view has no list rows; the list (and its 24 below) hides so sections stay 32 apart.
    public bool HasList => ListRows.Count > 0;

    public bool Become(DiscographySection next) =>
        Title == next.Title && ShowTitle == next.ShowTitle && InPlace.Become(GridRows, next.GridRows) && InPlace.Become(ListRows, next.ListRows);
}

/// <summary>A discography filter pill: All, or one type of release.</summary>
public sealed partial class DiscographyFilter(string title, Action<DiscographyFilter> pick) : ObservableObject
{
    public string Title { get; } = title;
    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Pick() => pick(this);
}

/// <summary>
/// Discography (from See discography), with filters: h1, then pills All / Albums / EPs / Singles / Featured in /
/// Remixer in / Appears in (only types with releases; no row with fewer than 2 types). All, the default, lists every
/// type under its 22/700 heading; one type shows only its cards, without a heading. The filter starts at All each time
/// the page opens (back/forward keeps this page, so it keeps its filter). The Wash takes the newest release's hue.
/// Sort Newest / Oldest / Title and the grid/list switch apply to what's shown.
/// </summary>
public sealed partial class DiscographyPageViewModel(ShellViewModel shell, Guid artistId, string name) : PageViewModel(shell)
{
    public override double WashHeight => 600;
    public override string Heading => "Discography";
    public override NavSection Section => NavSection.Artists;
    public override IReadOnlyList<string> SortOrders => ["Newest", "Oldest", "Title"];
    public override bool HasViewSwitch => true;
    public override Uri? LightingCover => _newest is { } a ? Shell.AlbumArt(a.Id, "Medium") : null;

    public Guid ArtistId { get; } = artistId;
    public string ArtistName { get; } = name;
    public ObservableCollection<DiscographySection> Sections { get; } = [];
    public ObservableCollection<DiscographyFilter> Filters { get; } = [];
    [ObservableProperty] private bool _hasFilters;
    private ArtistDto? _artist;
    private SimpleAlbumDto? _newest;

    /// <summary>The chosen type's title, or null for All.</summary>
    internal string? Filter { get; private set; }

    public override bool ShowsLibrary => true;

    protected override async Task Load()
    {
        _artist = await Api.Artist(ArtistId);
        _newest = Newest(_artist.Releases).FirstOrDefault();
        var types = Groups(_artist).Select(g => g.Title).ToList();
        IReadOnlyList<string> pills = types.Count >= 2 ? types.Prepend("All").ToList() : [];
        if (!pills.SequenceEqual(Filters.Select(f => f.Title)))
        {
            // The chosen type stays chosen while the artist still has it.
            if (Filter is not null && !pills.Contains(Filter)) Filter = null;
            Filters.Clear();
            foreach (var title in pills) Filters.Add(new DiscographyFilter(title, Pick) { IsSelected = title == (Filter ?? "All") });
        }
        HasFilters = Filters.Count > 0;
        Resort();
        Relight();
    }

    private void Pick(DiscographyFilter f)
    {
        var filter = f.Title == "All" ? null : f.Title;
        if (filter == Filter) return; // the active pill again: nothing
        Filter = filter;
        foreach (var x in Filters) x.IsSelected = x == f;
        Resort();
    }

    /// <summary>A card: other artists' releases are "artist line" + " · year", where only the artists trim.</summary>
    private CardViewModel Card(string group, SimpleAlbumDto a) =>
        OwnOrCompilation(group, a) ? Shell.AlbumCard(a, a.TypeAndYear()) : Shell.AlbumCard(a);

    private static bool OwnOrCompilation(string group, SimpleAlbumDto a) =>
        group is "Albums" or "EPs" or "Singles" || a.Type == AlbumType.Compilation;

    /// <summary>Discography card subtitles: own releases "Album · 2019"; other artists' releases their artist line, "Charli Brix · 2023"; compilations "Compilation · 2019".</summary>
    internal static string Subtitle(string group, SimpleAlbumDto a)
    {
        if (OwnOrCompilation(group, a)) return a.TypeAndYear();
        return a.ArtistAndYear(); // the release's full artist line; the card trims it, the year stays
    }

    private static int Kind(SimpleAlbumDto a) => a.Type switch { AlbumType.EP or AlbumType.MiniAlbum => 1, AlbumType.Single => 2, _ => 0 };

    /// <summary>Newest first (year, then the full date), then albums, EPs, singles, then title (iOS ReleaseGroup.newest).</summary>
    internal static IEnumerable<SimpleAlbumDto> Newest(IEnumerable<SimpleAlbumDto> r) =>
        r.NewestFirst().ThenBy(Kind).ThenBy(a => a.Name, Grid.Text);

    private IEnumerable<SimpleAlbumDto> Ordered(IEnumerable<SimpleAlbumDto> r) => CurrentSort switch
    {
        "Oldest" => r.OldestFirst().ThenBy(Kind).ThenBy(a => a.Name, Grid.Text),
        "Title" => r.OrderBy(a => a.Name, Grid.Text),
        _ => Newest(r),
    };

    /// <summary>The artist's releases split as iOS does: own Albums / EPs / Singles, then Featured in, Remixer in, Appears in.</summary>
    internal static List<ReleaseGroup> Groups(ArtistDto a)
    {
        var seen = a.Releases.Select(r => r.Id).ToHashSet();
        List<SimpleAlbumDto> Fresh(IEnumerable<SimpleAlbumDto> list) => list.Where(x => seen.Add(x.Id)).ToList();
        List<ReleaseGroup> groups =
        [
            new("Albums", a.Releases.Where(r => Kind(r) == 0).ToList()),
            new("EPs", a.Releases.Where(r => Kind(r) == 1).ToList()),
            new("Singles", a.Releases.Where(r => Kind(r) == 2).ToList()),
            new("Featured in", Fresh(Newest(a.FeaturedIn))),
            new("Remixer in", Fresh(Newest(a.RemixerIn))),
            new("Appears in", Fresh(Newest(a.InCompilation))),
        ];
        return groups.Where(g => g.Albums.Count > 0).ToList();
    }

    public override void Resort()
    {
        if (_artist is null) return;
        List<DiscographySection> sections = [];
        foreach (var group in Groups(_artist).Where(g => Filter is null || g.Title == Filter))
        {
            var sorted = Ordered(group.Albums).ToList();
            IReadOnlyList<CardGridRow> grid = ListView ? [] : Grid.Rows(sorted.Select(a => Card(group.Title, a)), Shell.CardColumns);
            IReadOnlyList<ListRowViewModel> list = ListView
                ? sorted.Select(a => new ListRowViewModel(a.Name, Subtitle(group.Title, a), Shell.Art(a.Artworks), () => Shell.OpenAlbum(a.Id)) { Target = ShellViewModel.AlbumTarget(a) }).ToList()
                : [];
            sections.Add(new DiscographySection(group.Title, Filter is null, grid, list));
        }
        Sections.ShowInstead(sections);
    }
}
