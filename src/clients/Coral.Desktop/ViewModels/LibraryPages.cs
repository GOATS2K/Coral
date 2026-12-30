using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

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
    public static readonly StringComparer Text = SystemCulture.Names;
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
    /// <summary>Every row is greyed (their music folders are gone): Play and Shuffle are off.</summary>
    [ObservableProperty] private bool _allGone;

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
        var gone = p.Gone ?? [];
        var count = p.TrackCount + gone.Count;
        _details = $"Playlist · {ModelExtensions.Count(count, "track")}" + (count > 0 ? $" · {ModelExtensions.Length(p.DurationInSeconds + gone.Sum(g => g.DurationInSeconds))}" : "");
        if (Shell.HasDownloads && Download is null)
        {
            Download = new PageDownload(Shell.Downloads, Services.DownloadScope.Playlist, Id, () => DownloadThis().Forget(),
                () => Shell.StopDownload(Services.DownloadScope.Playlist, Id), () => _tracks)
            {
                OfflineClick = Shell.ShowOfflineDownload,
            };
            Download.Changed += () => OnPropertyChanged(nameof(Details));
            OnPropertyChanged(nameof(Download));
        }
        Mosaic = InPlace.Covers(Mosaic, Shell.Mosaic(p.Artworks))!;
        _saved = EntriesOf(p);
        ShowEntries(_saved);
    }

    /// <summary>All entries in their order, also those whose track is gone: a row moves by its place among all.</summary>
    private List<PlaylistTrackDto> EntriesOf(PlaylistDto p)
    {
        var gone = p.Gone ?? [];
        _gone = gone.ToDictionary(g => g.Id);
        return p.Tracks.Concat(gone.Select(g => new PlaylistTrackDto { Id = g.Id, Position = g.Position, AddedAt = g.AddedAt, Track = g.AsTrack() }))
            .OrderBy(t => t.Position).ToList();
    }

    private Dictionary<Guid, GonePlaylistTrackDto> _gone = [];
    private List<PlaylistTrackDto> Playable() => _entries.Where(e => !_gone.ContainsKey(e.Id)).ToList();
    private List<QueueItem> QueueItems() => Playable().Select(e => QueueItem.Of(e, Id)).ToList();

    /// <summary>The rows, in this order of entries. A row plays from its place at the time of the click.</summary>
    private void ShowEntries(IReadOnlyList<PlaylistTrackDto> entries)
    {
        _entries = entries.ToList();
        _tracks = Playable().Select(t => t.Track).ToList();
        AllGone = _tracks.Count == 0 && _entries.Count > 0;
        Tracks.ShowInstead(_entries.Select((e, i) =>
        {
            var row = _gone.TryGetValue(e.Id, out var gone) ? TrackRowViewModel.OfGone(gone, i, Shell)
                : new TrackRowViewModel(e.Track, i, e.Track.ArtistLine(), Shell.AlbumArt(e.Track.Album.Id),
                    () => Shell.Player.Play(QueueItems(), Math.Max(0, Playable().FindIndex(x => x.Id == e.Id)), Ctx));
            row.PlaylistId = Id;
            row.PlaylistTrackId = e.Id;
            return row;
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
    /// the server (the entry's own id, so the right copy of a track that is here twice moves). A queue started from
    /// this playlist follows at once. A failed save puts back the order the server last sent, and the queue's order from
    /// before the move, and shows "Couldn’t move &lt;title&gt;".
    /// </summary>
    public void Move(int from, int to)
    {
        if (from < 0 || from >= _entries.Count) return;
        to = Math.Clamp(to, 0, _entries.Count - 1);
        if (from == to || !TryReorder()) return;
        var before = _entries.ToList();
        var entry = _entries[from];
        _entries.RemoveAt(from);
        _entries.Insert(to, entry);
        _tracks = Playable().Select(e => e.Track).ToList();
        Tracks.Move(from, to);
        var queue = Shell.Player.FollowPlaylist(Id, before, _entries);
        PlayerChanged();
        if (from == 0 || to == 0) Relight(); // the wash takes the first cover's hue
        _saving = Save(_saving, entry, to, ++_moveVersion, queue);
    }

    /// <summary>All moves sent so far have finished (tests).</summary>
    public Task Saved => _saving;

    private async Task Save(Task before, PlaylistTrackDto entry, int to, int version, QueueOrder? queue)
    {
        await before; // never throws: each save catches its own failure
        if (version <= _dropped) return;
        try
        {
            var p = await Api.MovePlaylistTrack(Id, entry.Id, to);
            _saved = EntriesOf(p);
            // The newest answer: show the server's order only when it differs from the screen.
            if (version != _moveVersion) return;
            if (!_saved.Select(e => e.Id).SequenceEqual(_entries.Select(e => e.Id)))
            {
                Shell.Player.FollowPlaylist(Id, _entries, _saved);
                ShowEntries(_saved);
            }
            // The mosaic shows the first covers, and the change puts the playlist first in the sidebar.
            Mosaic = Shell.Mosaic(p.Artworks);
            await Shell.LoadSidebar();
        }
        catch (Exception e)
        {
            Guard.Log("move in a playlist", e);
            _dropped = _moveVersion;
            // The queue changed meanwhile (Play next, another start): it takes the order of the playlist
            if (queue is null || !Shell.Player.PutBack(queue)) Shell.Player.FollowPlaylist(Id, _entries, _saved);
            ShowEntries(_saved);
            Shell.Tell(e, $"Couldn’t move {entry.Track.Title}", Shell.AlbumArt(entry.Track.Album.Id));
        }
    }

    // MARK: More like this

    private const int RecommendationsFirst = 10;
    private const int RecommendationsMore = 50;

    private List<PlaylistRecommendationViewModel> _recommendations = [];
    private int _recommendationsShown = RecommendationsFirst;
    private bool _recommendationsAsked;
    private int _recommendationsFetch;

    /// <summary>The rows on screen: the first <see cref="RecommendationsFirst"/>, plus <see cref="RecommendationsMore"/> per Show more.</summary>
    public ObservableCollection<PlaylistRecommendationViewModel> MoreLikeThis { get; } = [];
    /// <summary>The server answered. Until then (and after a failed request) the section stays hidden.</summary>
    [ObservableProperty] private bool _recommendationsLoaded;

    /// <summary>The section: once loaded, for a playlist with tracks, online only (it needs the server).</summary>
    public bool ShowRecommendations => RecommendationsLoaded && _tracks.Count > 0 && !Shell.Offline;
    public bool HasMoreLikeThis => MoreLikeThis.Count > 0;
    /// <summary>"Coral hasn’t analysed these tracks yet." (iOS copy).</summary>
    public bool NoMoreLikeThis => ShowRecommendations && _recommendations.Count == 0;
    public bool CanShowMore => _recommendations.Count > _recommendationsShown;

    partial void OnRecommendationsLoadedChanged(bool value) => ShownChanged();

    private async Task FetchRecommendations()
    {
        _recommendationsAsked = true;
        var fetch = ++_recommendationsFetch;
        try
        {
            var tracks = await Api.RecommendationsForPlaylist(Id);
            if (fetch != _recommendationsFetch) return;
            _recommendations = tracks.Select(Recommendation).ToList();
            _recommendationsShown = RecommendationsFirst;
            RecommendationsLoaded = true;
            RefreshMoreLikeThis();
        }
        catch (Exception e)
        {
            Guard.Log("playlist recommendations", e);
            if (fetch != _recommendationsFetch) return;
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
        _recommendationsShown += RecommendationsMore;
        RefreshMoreLikeThis();
    }

    /// <summary>The refresh circle ("New recommendations"): asks again; ✓ rows go and the list is back to 10.</summary>
    // Can't fail: FetchRecommendations logs every error, and the section hides.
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

    private Task DownloadThis() => Shell.Guarded(async () => Shell.DownloadPlaylist(await Api.Playlist(Id)));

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
            Shell.Player.Play(QueueItems(), 0, Ctx);
        }
    }

    [RelayCommand]
    private void ShufflePlay()
    {
        if (!NothingToPlay()) Shell.Player.ShufflePlay(QueueItems(), Ctx);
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
    public ObservableCollection<CardViewModel> AlbumCards { get; } = [];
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
        _ => _tracks.Count == 0 && !AllGone,
    };
    /// <summary>Every track is greyed: Play and Shuffle are off.</summary>
    [ObservableProperty] private bool _allGone;
    public bool ShowPlay => !TabEmpty && (CanPlay || AllGone);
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
        var entries = tracks.Result.Tracks.OrderBy(t => t.Position).ToList();
        _tracks = entries.Select(t => t.Track).ToList();
        // By position, which can have gaps: a greyed row goes between the tracks around it
        var rows = entries.Select((e, i) => new PlacedRow(e.Position, new TrackRowViewModel(e.Track, i, e.Track.ArtistLine(), Shell.AlbumArt(e.Track.Album.Id),
                () => Shell.Play(_tracks, i, new PlaybackContext(PlaybackContextKind.Favourites, Guid.Empty)))))
            .Concat((tracks.Result.Gone ?? []).Select(g => new PlacedRow(g.Position, TrackRowViewModel.OfGone(g, g.Position, Shell))))
            .OrderBy(r => r.Position).Select(r => r.Row).ToList();
        AllGone = _tracks.Count == 0 && rows.Count > 0;
        Tracks.ShowInstead(rows);
        _albums = albums.Result.Select(a => Shell.AlbumCard(a)).ToList();
        _artists = artists.Result.Select(Shell.ArtistCell).ToList();
        IsLoaded = true;
        OnPropertyChanged(nameof(CanPlay));
        OnPropertyChanged(nameof(TabEmpty));
        OnPropertyChanged(nameof(ShowPlay));
        Resort();
        PlayerChanged();
    }

    private sealed record PlacedRow(int Position, TrackRowViewModel Row);

    public override void Resort()
    {
        AlbumCards.ShowInstead(_albums);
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

/// <summary>
/// Tracks: Find, the filters (Start from a track, Key, BPM), the sort chip, Play and Shuffle over the list. The server
/// sorts, finds and filters, 200 rows at a time. The list has a row for every track from the start (so the
/// scroll bar is the whole library's); a page loads when one of its rows is shown. Offline: the downloaded tracks.
/// </summary>
public sealed partial class TracksPageViewModel : PageViewModel
{
    private const string Alike = "Most alike", Bpm = "BPM", Key = "Key";

    public TracksPageViewModel(ShellViewModel shell) : base(shell)
    {
        _seed = Filter.Mix.Seed?.Id;
        Filter.PropertyChanged += (_, e) => { if (e.PropertyName is "") FilterChanged(); };
        Shell.PropertyChanged += (_, e) => { if (e.PropertyName is nameof(ShellViewModel.Offline)) FilterChanged(); };
    }

    /// <summary>Key, BPM and the tune the list starts from.</summary>
    public MixFilter Filter => Shell.TracksFilter;
    /// <summary>The server filters: not for the downloaded tracks shown offline, nor on a server without it.</summary>
    public bool CanFilter => Shell.FiltersTracks == true && !Shell.Offline;
    public bool ShowsCard => CanFilter && Filter.HasSeed;
    public bool ShowsFilters => CanFilter && !Filter.HasSeed;
    /// <summary>The filter the list should have now; null for none.</summary>
    private TrackMix? MixNow => CanFilter && Filter.Mix.IsFiltered ? Filter.Mix : null;
    /// <summary>The rows show their key and BPM while the list filters or sorts by them.</summary>
    public bool ShowsKeyAndBpm => MixNow is not null || CurrentSort is Bpm or Key;
    public bool NoMatches => _mix is not null && Tracks.Count == 0;

    /// <summary>The sort is a chip beside the filters, so the top bar has no button for it.</summary>
    public override bool HasSort => false;
    public string SortChip => $"Sort by: {CurrentSort}";
    /// <summary>The sort picked while the list starts from a track. It goes with the track, and isn't remembered.</summary>
    private string _seedSort = Alike;
    private Guid? _seed;
    public override string CurrentSort => ShowsCard ? _seedSort : base.CurrentSort;
    public override IReadOnlyList<SortChoice> SortChoices => !ShowsCard ? base.SortChoices :
        SortOrders.Prepend(Alike).Select(o => new SortChoice(o, o == _seedSort, () =>
        {
            _seedSort = o;
            FilterChanged();
        })).ToList();

    private void FilterChanged()
    {
        if (_seed != Filter.Mix.Seed?.Id) _seedSort = Alike;
        _seed = Filter.Mix.Seed?.Id;
        ToolsChanged();
        // A page left behind loads again when it shows (Stale). Offline with no downloads, the list stays as it is.
        // Signing out clears the filter too, and then there is no server to ask.
        if (Shell.Api is not null && Shell.CurrentPage == this && (!Shell.Offline || Shell.HasDownloads)) RequeryIfChanged().Forget();
    }

    /// <summary>The chips, the card and the rows' columns show the filter and the sort as they are now.</summary>
    private void ToolsChanged()
    {
        OnPropertyChanged("");
        if (Shell.CurrentPage == this) Shell.TrackInfo.Mixing = ShowsKeyAndBpm;
    }

    private Task RequeryIfChanged() => OtherList ? Requery() : Task.CompletedTask;

    /// <summary>The list has another filter or sort than it should, or is still the downloaded tracks with the server back.</summary>
    private bool OtherList => _mixAsked != MixNow || _sortAsked != SortNow || (_offline is not null && !Shell.Offline);

    /// <summary>The page shows, new or again. Online a page left behind loads again by itself (Stale), offline only here.</summary>
    internal void Opened()
    {
        ToolsChanged();
        if (Shell.Offline && Shell.HasDownloads) RequeryIfChanged().Forget();
    }

    protected override bool Stale => base.Stale || OtherList;

    public const int PageSize = 200;
    private static readonly PlaybackContext Ctx = new(PlaybackContextKind.Tracks, Guid.Empty);

    /// <summary>A row whose page hasn't loaded yet.</summary>
    internal static readonly SimpleTrackDto Unloaded = new()
    {
        Id = Guid.Empty, Title = "", DurationInSeconds = 0, TrackNumber = 0, DiscNumber = 0, Artists = [], Genres = [], Favorited = false,
        Album = new SimpleTrackAlbumDto { Id = Guid.Empty, Name = "" }, Format = new AudioFormatDto { SampleRate = 0, Bitrate = 0 },
    };

    public override string Heading => "Tracks";
    public override NavSection Section => NavSection.Tracks;
    public override bool HasWash => false;
    /// <summary>Recently modified: not for the downloaded tracks shown offline (they have no file date), nor on a server without it.</summary>
    public override IReadOnlyList<string> SortOrders =>
    [
        "Title", "Artist", "Album",
        .. (_offline is null || !Shell.Offline) && (Shell.SortsByModified ?? SavedSort == RecentlyModified) ? [RecentlyModified] : Array.Empty<string>(),
        .. !Shell.Offline && (Shell.FiltersTracks ?? SavedSort is Bpm or Key) ? [Bpm, Key] : Array.Empty<string>(),
    ];

    [ObservableProperty] private string _find = "";
    [ObservableProperty] private string _countLine = "";
    public ObservableCollection<TrackRowViewModel> Tracks { get; } = [];

    /// <summary>The list's tracks by row; null where the page hasn't loaded.</summary>
    private SimpleTrackDto?[] _rows = [];
    private readonly HashSet<int> _asked = [];
    /// <summary>Offline: the downloaded tracks shown, else null.</summary>
    private List<SimpleTrackDto>? _offline;
    private TrackSort _sort;
    /// <summary>The shown list's filter; null for none.</summary>
    private TrackMix? _mix;
    /// <summary>What the last load asked for. It can still be on its way.</summary>
    private TrackSort _sortAsked;
    private TrackMix? _mixAsked;
    private int? _libraryCount;
    /// <summary>The shown list's Find text.</summary>
    private string _query = "";
    /// <summary>The Find text for the next load.</summary>
    private string _typed = "";
    /// <summary>Counts the loads: a page that comes back for an older sort, Find or filter is dropped.</summary>
    private int _generation;
    private int _findVersion;
    private bool _askedServer;

    public override bool ShowsLibrary => true;
    protected override TimeSpan FreshFor => WholeLibraryFreshFor;

    private TrackSort SortNow => CurrentSort switch
    {
        "Artist" => TrackSort.Artist,
        "Album" => TrackSort.Album,
        RecentlyModified => TrackSort.Modified,
        Bpm => TrackSort.Bpm,
        Key => TrackSort.Key,
        Alike => TrackSort.Alike,
        _ => TrackSort.Title,
    };

    partial void OnFindChanged(string value) => FindLater(value).Forget();

    /// <summary>Find asks the server once typing stops for 250 ms.</summary>
    private async Task FindLater(string value)
    {
        var version = ++_findVersion;
        if (_offline is null) await Task.Delay(250);
        if (version != _findVersion) return;
        _typed = value.Trim();
        await Requery();
    }

    public override void Resort()
    {
        ToolsChanged();
        Requery().Forget();
    }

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
        var gen = _generation + 1;
        try
        {
            await LoadList();
        }
        catch when (gen == _generation)
        {
            // The old list still shows: what was asked for loads with the next change, visit or time online.
            (_sortAsked, _mixAsked) = (_sort, _mix);
            throw;
        }
    }

    private async Task LoadList()
    {
        var gen = ++_generation;
        var sort = _sortAsked = SortNow;
        var mix = _mixAsked = MixNow;
        if (Shell.Offline)
        {
            ShowOffline();
            return;
        }
        var query = _typed;
        // Another sort, Find or filter puts other tracks at the picked rows
        Shell.ClearPick();
        TrackPageDto first;
        try
        {
            first = await Api.TrackPage(sort, query, 0, PageSize, mix: mix);
            if (gen != _generation) return;
            if (sort == TrackSort.Modified) Shell.SortsByModified = true;
            if (sort is TrackSort.Bpm or TrackSort.Key) Shell.FiltersTracks = true;
        }
        catch (CoralApiException e) when (sort is TrackSort.Modified or TrackSort.Bpm or TrackSort.Key && e.Status == System.Net.HttpStatusCode.BadRequest)
        {
            if (gen != _generation) return;
            Console.Error.WriteLine($"[Coral] the server has no sort by {sort}: {e.Message}");
            if (sort == TrackSort.Modified) Shell.SortsByModified = false;
            else Shell.FiltersTracks = false;
            sort = _sortAsked = SortNow;
            mix = _mixAsked = MixNow;
            first = await Api.TrackPage(sort, query, 0, PageSize, mix: mix);
            if (gen != _generation) return;
        }
        _offline = null;
        _sort = sort;
        _mix = mix;
        _query = query;
        _rows = new SimpleTrackDto?[first.Total];
        _asked.Clear();
        _asked.Add(0);
        for (var i = 0; i < first.Tracks.Count && i < _rows.Length; i++) _rows[i] = first.Tracks[i];
        ShowCount(first.Total);
        Tracks.ShowInstead(_rows.Select((t, i) => Row(t ?? Unloaded, i)).ToList());
        PlayerChanged();
        ToolsChanged();
        if ((Shell.SortsByModified != true || Shell.FiltersTracks is null) && !_askedServer) Extras = AskServer();
    }

    /// <summary>The library's count, also while Find has text. With a filter, the matches.</summary>
    private void ShowCount(int total)
    {
        if (_mix is null && _query.Length == 0) _libraryCount = total;
        CountLine = (_mix is null ? _libraryCount : total) is { } n ? ModelExtensions.Count(n, "track") : "";
    }

    /// <summary>
    /// Once a visit, after the tracks show: a server that sorts by BPM also filters, and one that sends albums their
    /// modified date also sorts tracks by it.
    /// </summary>
    private async Task AskServer()
    {
        _askedServer = true;
        var api = Api;
        if (Shell.FiltersTracks is null)
        {
            var filters = true;
            try
            {
                await api.TrackPage(TrackSort.Bpm, "", 0, 1);
            }
            catch (CoralApiException e) when (e.Status == System.Net.HttpStatusCode.BadRequest)
            {
                Console.Error.WriteLine($"[Coral] the server doesn't filter tracks: {e.Message}");
                filters = false;
            }
            if (Shell.Api != api) return;
            Shell.FiltersTracks = filters;
            ToolsChanged();
        }
        if (Shell.SortsByModified != true)
        {
            var albums = await api.RecentlyAddedAlbums();
            if (Shell.Api != api) return;
            Shell.SortsByModified = albums.Any(a => a.ModifiedAt is not null);
        }
        // The remembered order, on a server updated since it was last asked
        if (_offline is null) await RequeryIfChanged();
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
                var ids = await Api.TrackIds(_sort, _query, start, count, mix: _mix);
                for (var j = 0; j < ids.Count && j < count; j++) result[at + j] = Unloaded with { Id = ids[j] };
            }
            else
            {
                for (var done = 0; done < count; done += 600)
                {
                    var page = await Api.TrackPage(_sort, _query, start + done, Math.Min(600, count - done), mix: _mix);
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
        if (_asked.Add(page)) LoadPage(page).Forget();
    }

    private async Task LoadPage(int page)
    {
        // Another list can come while this page loads: its rows are other tracks.
        var rows = _rows;
        try
        {
            var r = await Api.TrackPage(_sort, _query, page * PageSize, PageSize, mix: _mix);
            if (rows != _rows) return;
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
        catch (Exception e)
        {
            // Shown again, it asks again.
            if (rows == _rows) _asked.Remove(page);
            Guard.Log($"Tracks page {page}", e);
        }
    }

    private TrackRowViewModel Row(SimpleTrackDto t, int i) =>
        new(t, i, t == Unloaded ? "" : t.ArtistLine(), t == Unloaded ? null : Shell.AlbumArt(t.Album.Id), () => PlayFrom(i));

    /// <summary>Offline: the downloaded tracks, found and sorted here (they are few).</summary>
    private void ShowOffline()
    {
        var q = _query = _typed;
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
        (_sort, _mix) = (SortNow, null);
        ShowCount(_offline.Count);
        Tracks.ShowInstead(_offline.Select((t, i) => Row(t, i)).ToList());
        PlayerChanged();
        ToolsChanged();
    }

    /// <summary>This row and the next 500 of the list, in its sort, Find and filter, and up to 100 rows before it for Previous.</summary>
    private void PlayFrom(int index)
    {
        if (_offline is { } offline)
        {
            Shell.Play(offline, index, Ctx);
            return;
        }
        var (sort, query, mix) = (_sort, _query, _mix);
        var from = Math.Max(0, index - ShellViewModel.QueueBefore);
        Shell.PlayFromServer(async () => (await Api.TrackPage(sort, query, from, index - from + ShellViewModel.QueueMax, mix: mix)).Tracks,
            index - from, Ctx, shuffleOff: false, failed: "Can’t play. Try again.").Forget();
    }

    [RelayCommand]
    private void Play()
    {
        if (_rows.Length == 0) return;
        Shell.Player.Shuffle = false;
        PlayFrom(0);
    }

    /// <summary>Random tracks. Empty Find and no filter: no tracks over 20 minutes and no hidden tracks.</summary>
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
        // Random tracks for the Find text and filter the shown list is for (typing waits 250 ms).
        var (query, mix) = (_query, _mix);
        await Shell.PlayFromServer(() => Api.Shuffle(query, ShellViewModel.QueueMax, mix: mix), 0, Ctx, shuffleOff: true,
            failed: "Can’t shuffle. Try again.");
    }

    /// <summary>The hidden tracks as last read (offline, from the cache); none when there is no copy.</summary>
    private async Task<HashSet<Guid>> HiddenIds()
    {
        try
        {
            return (await Api.ExcludedTracks()).Select(e => e.Track.Id).ToHashSet();
        }
        catch (Exception e)
        {
            Guard.Log("hidden tracks", e);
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

/// <summary>Albums: the 6-column card grid (row gap 28) or the list; sort Recently added / Recently modified / Title / Artist / Year.</summary>
public sealed partial class AlbumsPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Albums";
    public override NavSection Section => NavSection.Albums;
    public override bool HasWash => false;
    public override bool KeepsPlace => true;
    /// <summary>Recently modified only when the server sends the dates.</summary>
    public override IReadOnlyList<string> SortOrders => _albums.Any(a => a.ModifiedAt is not null)
        ? ["Recently added", RecentlyModified, "Title", "Artist", "Year"]
        : ["Recently added", "Title", "Artist", "Year"];
    public override string? FilterKey => "Albums";
    public override bool HasViewSwitch => true;
    public ObservableCollection<CardViewModel> Cards { get; } = [];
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
        // To the second, as Coral.Web
        RecentlyModified => albums.OrderByDescending(a => (a.ModifiedAt ?? a.CreatedAt).ToUnixTimeSeconds()).ThenBy(a => a.Name, Grid.Text),
        "Title" => albums.OrderBy(a => a.Name, Grid.Text),
        "Artist" => albums.OrderBy(a => a.ArtistLine(), Grid.Text).ThenNewestFirst().ThenBy(a => a.Name, Grid.Text),
        "Year" => albums.NewestFirst().ThenBy(a => a.Name, Grid.Text),
        _ => albums.OrderByDescending(a => a.CreatedAt),
    };

    public override void Resort()
    {
        var sorted = Sorted(_albums, CurrentSort).Where(a => Shows(new AlbumTarget(a.Id, a.Name, a.Artists, null))).ToList();
        Cards.ShowInstead(ListView ? [] : sorted.Select(a => Shell.AlbumCard(a)).ToList());
        ListRows.ShowInstead(ListView ? sorted.Select(Row).ToList() : []);
        FilterResult(sorted.Count, _albums.Count, "albums");
    }

    private ListRowViewModel Row(SimpleAlbumDto a) =>
        new(a.Name, a.ArtistAndYear(), Shell.Art(a.Artworks), () => Shell.OpenAlbum(a.Id))
        {
            Target = ShellViewModel.AlbumTarget(a),
        };
}
