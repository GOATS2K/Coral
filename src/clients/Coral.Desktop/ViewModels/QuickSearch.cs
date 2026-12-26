using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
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
    /// <summary>A track's row for its key and BPM (<c>TrackCells</c>); null on the rest.</summary>
    public TrackRowViewModel? Track { get; } = target is TrackTarget t ? new TrackRowViewModel(t.Track, 0, null, null, () => { }) : null;
    public bool IsArtist => Kind == QuickKind.Artist;
    public bool IsPlaylist => Kind == QuickKind.Playlist;
    public bool IsCover => Kind is QuickKind.Track or QuickKind.Album;
    public string Action => Kind == QuickKind.Track ? "Play" : "Open";
    /// <summary>The kind a screen reader says: "Track", "Album", "Artist", "Playlist" (none on Show all results).</summary>
    public string? KindName => Kind switch
    {
        QuickKind.Track => "Track",
        QuickKind.Album => "Album",
        QuickKind.Artist => "Artist",
        QuickKind.Playlist => "Playlist",
        _ => null,
    };

    /// <summary>
    /// "Title, Kind, detail" for screen readers. A second line that already starts with the kind ("Track · Artist",
    /// "Artist") says it once.
    /// </summary>
    public string Name
    {
        get
        {
            if (KindName is not { } kind) return Title;
            var detail = Subtitle == kind ? "" : Subtitle.StartsWith($"{kind} · ", StringComparison.Ordinal) ? Subtitle[(kind.Length + 3)..] : Subtitle;
            return detail.Length > 0 ? $"{Title}, {kind}, {detail}" : $"{Title}, {kind}";
        }
    }

    [ObservableProperty] private bool _isSelected;

    /// <summary>What picking it does (set by the panel).</summary>
    public Action? Open { get; init; }
}

/// <summary>A group under its 13/18 600 header: Recent searches, Top result, Tracks, Albums, Artists, Playlists.</summary>
public sealed record QuickGroup(string Header, IReadOnlyList<QuickRow> Rows);

/// <summary>
/// Quick search (Ctrl+K, ⌘K on macOS): a panel in the modal layer with its own text. The empty field shows Recent
/// searches; text shows Top result, Tracks, Albums, Artists and the user's playlists, then Show all results.
/// Used on the UI thread only. Each change of text bumps <see cref="_version"/>; an answer is shown only when it is
/// still for the latest version, so a late answer for older text never replaces newer rows.
/// </summary>
public sealed partial class QuickSearchViewModel : ObservableObject
{
    public const string Hint = "Check the spelling, or try an artist, album or track name.";
    public const string NoServer = "Couldn’t reach the server.";

    /// <summary>Typing stops this long before the search starts.</summary>
    public static TimeSpan Debounce { get; set; } = TimeSpan.FromMilliseconds(150);
    /// <summary>The spinner shows after this long with no answer for the current text.</summary>
    public static TimeSpan SpinnerAfter { get; set; } = TimeSpan.FromMilliseconds(300);

    public QuickSearchViewModel(ShellViewModel shell)
    {
        Shell = shell;
        ShowAll = new QuickRow(QuickKind.ShowAll, "Show all results", "", null, null, null) { Open = () => Shell.SearchText = _shownFor ?? Query.Trim() };
        ShowRecent();
    }

    public ShellViewModel Shell { get; }

    [ObservableProperty] private string _query = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowList), nameof(HasGroups), nameof(ShowShowAll))]
    private IReadOnlyList<QuickGroup> _groups = [];
    [ObservableProperty] private bool _loading;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowNoResults), nameof(NoResultsTitle))]
    private string? _noResultsFor;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowList), nameof(ShowError))]
    private string? _error;

    /// <summary>The last row under results: opens the Search page with the text.</summary>
    public QuickRow ShowAll { get; }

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

    /// <summary>Enter came before the answer for the current text: the first row is picked when it comes.</summary>
    public bool EnterWaiting { get; private set; }

    /// <summary>The text whose answer the rows show (null: recent searches, or nothing yet).</summary>
    private string? _shownFor;

    /// <summary>The text whose answer the rows show; null under Recent searches or an error.</summary>
    public string? ShownFor => _shownFor;
    private int _version;
    private CancellationTokenSource? _cts;

    public void Select(QuickRow? row)
    {
        foreach (var r in Rows) r.IsSelected = r == row;
        OnPropertyChanged(nameof(Selected));
    }

    /// <summary>The mouse over a row selects it (a waiting Enter gives way).</summary>
    public void Hover(QuickRow row)
    {
        if (row == Selected) return;
        EnterWaiting = false;
        Select(row);
    }

    /// <summary>Up and Down: the selection moves and stops at the ends.</summary>
    public void Move(int delta)
    {
        EnterWaiting = false;
        var rows = Rows;
        if (rows.Count == 0) return;
        var at = Selected is { } s ? rows.ToList().IndexOf(s) : -1;
        Select(rows[Math.Clamp(at + delta, 0, rows.Count - 1)]);
    }

    /// <summary>Enter: picks the selected row, or waits for the answer to the current text.</summary>
    public void Enter()
    {
        var q = Query.Trim();
        if (q.Length > 0 && _shownFor != q)
        {
            if (Error is null) EnterWaiting = true;
            return;
        }
        if (Selected is { } row) Pick(row);
    }

    /// <summary>Closes the panel, then does what the row does.</summary>
    public void Pick(QuickRow row)
    {
        EnterWaiting = false;
        Close();
        row.Open?.Invoke();
    }

    /// <summary>Esc, the scrim, Ctrl+K again or a pick: any search in flight is dropped.</summary>
    public void Close()
    {
        EnterWaiting = false;
        _version++;
        _cts?.Cancel();
        if (Shell.Modal == this) Shell.Modal = null;
    }

    partial void OnQueryChanged(string value)
    {
        EnterWaiting = false;
        var q = value.Trim();
        _version++;
        _cts?.Cancel();
        if (q.Length == 0)
        {
            Loading = false;
            NoResultsFor = null;
            Error = null;
            _shownFor = null;
            ShowRecent();
            return;
        }
        // A space at the end: the rows already show this text.
        if (q == _shownFor && Error is null)
        {
            Loading = false;
            return;
        }
        Run(q, _version).Forget();
    }

    [RelayCommand]
    private void TryAgain()
    {
        var q = Query.Trim();
        if (q.Length == 0) return;
        _version++;
        _cts?.Cancel();
        Run(q, _version).Forget();
    }

    private async Task Run(string q, int version)
    {
        var cts = _cts = new CancellationTokenSource();
        SpinnerLater(version, cts.Token).Forget();
        try
        {
            await Task.Delay(Debounce, cts.Token);
            if (Shell.Api is not { } api) return;
            var r = await api.Search(q, SearchType.All, 24, cts.Token);
            if (version != _version || Shell.Modal != this) return;
            Loading = false;
            ShowResult(q, r);
            if (EnterWaiting)
            {
                EnterWaiting = false;
                if (Rows.FirstOrDefault() is { } first) Pick(first);
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch (CoralApiException e)
        {
            Guard.Log("quick search", e);
            if (version != _version) return;
            Loading = false;
            EnterWaiting = false;
            ShowFailure(e.Message);
        }
        catch (Exception e)
        {
            // Run is fired and forgotten: without this, a bug here leaves the old rows and no trace.
            Console.Error.WriteLine($"[Coral] quick search: {e}");
            if (version != _version) return;
            Loading = false;
            EnterWaiting = false;
            ShowFailure(Guard.Text(e));
        }
        finally
        {
            // The search is over, so its spinner must not start any more.
            cts.Cancel();
        }
    }

    private async Task SpinnerLater(int version, CancellationToken ct)
    {
        try { await Task.Delay(SpinnerAfter, ct); }
        catch (OperationCanceledException) { return; }
        if (version == _version && !ct.IsCancellationRequested) Loading = true;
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
        _shownFor = query;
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
            .Select(p => new QuickRow(QuickKind.Playlist, p.Name, ModelExtensions.Count(p.Playlist.TrackCount, "track"), null, p.Mosaic, p.Target)
            {
                Open = () => Shell.OpenPlaylist(p.Playlist.Id, p.Name),
            }).ToList();
        if (playlists.Count > 0) groups.Add(new QuickGroup("Playlists", playlists));
        Show(groups);
        if (groups.Count == 0) NoResultsFor = query;
    }

    public void ShowFailure(string? message)
    {
        Show([]);
        _shownFor = null;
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
        top.Artist is { } a ? ArtistRow(a)
        : top.Album is { } al ? new QuickRow(QuickKind.Album, al.Name, ModelExtensions.DotLine("Album", al.ArtistLine()), Shell.Art(al.Artworks), null, ShellViewModel.AlbumTarget(al))
        {
            Open = () => OpenAlbum(al),
        }
        : top.Track is { } t ? new QuickRow(QuickKind.Track, t.Title, $"Track · {t.ArtistLine()}", Shell.AlbumArt(t.Album.Id), null, new TrackTarget(t.Simple()))
        {
            Open = () => PlayTrack(t.Simple(), Query.Trim()),
        }
        : null;

    private QuickRow TrackRow(TrackDto t) =>
        new(QuickKind.Track, t.Title, $"{t.ArtistLine()} · {t.Album.Name}", Shell.AlbumArt(t.Album.Id), null, new TrackTarget(t.Simple()))
        {
            Open = () => PlayTrack(t.Simple(), Query.Trim()),
        };

    private QuickRow AlbumRow(SimpleAlbumDto a) =>
        new(QuickKind.Album, a.Name, a.ArtistAndYear(), Shell.Art(a.Artworks), null, ShellViewModel.AlbumTarget(a))
        {
            Open = () => OpenAlbum(a),
        };

    private QuickRow ArtistRow(SimpleArtistDto a) =>
        new(QuickKind.Artist, a.Name, "Artist", null, null, new ArtistTarget(a.Id, a.Name))
        {
            Open = () => OpenArtist(a.Id, a.Name),
        };

    private QuickRow RecentRow(RecentSearch item) => item.Kind switch
    {
        RecentSearchKind.Artist => new QuickRow(QuickKind.Artist, item.Title, item.Subtitle, null, null, new ArtistTarget(item.Id, item.Title))
        {
            Open = () => OpenArtist(item.Id, item.Title),
        },
        RecentSearchKind.Album => new QuickRow(QuickKind.Album, item.Title, item.Subtitle, item.AlbumId is { } id ? Shell.AlbumArt(id) : null, null,
            item.Album is { } a ? ShellViewModel.AlbumTarget(a) : new AlbumTarget(item.Id, item.Title, [], null))
        {
            Open = () => Remember(item, () => Shell.OpenAlbum(item.Id)),
        },
        _ => new QuickRow(QuickKind.Track, item.Title, item.Subtitle, item.AlbumId is { } album ? Shell.AlbumArt(album) : null, null,
            item.Track is { } t ? new TrackTarget(t) : null)
        {
            Open = () =>
            {
                if (item.Track is { } t) PlayTrack(t, t.Title);
            },
        },
    };

    // MARK: Picking (as the Search page's Top result and its Recent searches)

    /// <summary>A track plays alone with the search as its context, unless it is greyed offline (the toast says why).</summary>
    private void PlayTrack(SimpleTrackDto t, string context)
    {
        var target = new TrackTarget(t);
        if (Shell.Downloads.Missing(target))
        {
            DownloadMarks.Blocked?.Invoke(target);
            return;
        }
        Remember(RecentSearches.Track(t), () => Shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, context)));
    }

    private void OpenAlbum(SimpleAlbumDto a) => Remember(RecentSearches.Album(a), () => Shell.OpenAlbum(a.Id));

    private void OpenArtist(Guid id, string name) => Remember(RecentSearches.Artist(id, name), () => Shell.OpenArtist(id, name));

    /// <summary>Added to Recent searches (or moved to the top), then done; an open Search page shows the new list.</summary>
    private void Remember(RecentSearch item, Action then)
    {
        Shell.RecentSearches.Add(item);
        if (Shell.CurrentPage is SearchPageViewModel page) page.RefreshRecent();
        then();
    }
}
