using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>A titled card row ("Recently added", "Releases"...), hidden when empty.</summary>
public sealed partial class CardSection(string title, IReadOnlyList<CardViewModel> cards, string? seeAll = null, Action? openAll = null, string? emptyLine = null) : ObservableObject, IInPlace<CardSection>
{
    private Action? _openAll = openAll;

    /// <summary>A 1px rule 32px above the heading, between the album's Sonically similar and More by.</summary>
    [ObservableProperty] private bool _ruleAbove;

    public string Title { get; } = title;
    /// <summary>Recommendations hide offline (Sonically similar, More like this).</summary>
    public bool ServerOnly { get; init; }
    /// <summary>A section waiting on plays keeps its header and says so in one line.</summary>
    public string? EmptyLine { get; } = cards.Count == 0 ? emptyLine : null;
    public IReadOnlyList<CardViewModel> Cards { get; } = cards;
    public string? SeeAll { get; } = seeAll;
    /// <summary>"See all" shows only where there's a page to go to.</summary>
    public bool HasSeeAll => SeeAll is not null && _openAll is not null;

    [RelayCommand]
    private void OpenAll() => _openAll?.Invoke();

    public bool Become(CardSection next)
    {
        if (Title != next.Title || SeeAll != next.SeeAll || EmptyLine != next.EmptyLine || ServerOnly != next.ServerOnly) return false;
        if (!InPlace.Become(Cards, next.Cards)) return false;
        _openAll = next._openAll;
        RuleAbove = next.RuleAbove;
        return true;
    }
}

// MARK: Home

/// <summary>Home: Recently added, Most played, New to you, Not played yet, Playlists. Empty sections are hidden.</summary>
public sealed partial class HomePageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override double WashHeight => 520;
    public override string Heading => "Home";
    /// <summary>A row shows as many as fit: up to 12, as on web.</summary>
    private const int RowCards = 12;
    public override string? LoadingText => "Loading your library…";
    public override NavSection Section => NavSection.Home;
    public ObservableCollection<CardSection> Sections { get; } = [];

    /// <summary>The server has no music yet.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowAddMusic))] private bool _noMusic;

    /// <summary>"Add your music": no music, and no scan on the card (queued, held or running). Never both at once.</summary>
    public bool ShowAddMusic => NoMusic && Shell.Scans.Line is null;

    private bool _following;

    /// <summary>
    /// The scan card came or went. A scan that starts after Home said "no music" (held before a restart, or "Scan all
    /// folders now" from another client): Home follows it to its first albums.
    /// </summary>
    internal void ScanCardChanged()
    {
        OnPropertyChanged(nameof(ShowAddMusic));
        OnPropertyChanged(nameof(ShowAnalysisCard));
        if (NoMusic && Shell.Scans.Line is not null && Shell.CurrentPage == this) StartFollowing();
    }

    private void StartFollowing()
    {
        if (_following) return;
        _following = true;
        Follow().Forget();

        async Task Follow()
        {
            try
            {
                await FollowFirstScan();
            }
            finally
            {
                _following = false;
            }
        }
    }
    [ObservableProperty] private bool _isAdmin;

    public override bool ShowsLibrary => true;

    /// <summary>The server's sound analysis status, for the card of the first analysis (admins).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowAnalysisCard), nameof(AnalysisCardLine), nameof(AnalysisFraction))]
    private SoundAnalysisStatusDto? _analysis;

    /// <summary>The card shows (see <see cref="AnalysisNotice"/>). Never together with the scan card.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowAnalysisCard))] private bool _analysisNoticeShows;

    public bool ShowAnalysisCard => AnalysisNoticeShows && Shell.Scans.Line is null;
    public string AnalysisCardLine => Analysis is { } a
        ? $"Coral is finding music that sounds alike · {AnalysisNotice.TimeLeft(a) ?? $"{a.AnalysedTracks:N0} of {a.TotalTracks:N0}"}"
        : "";
    public double AnalysisFraction => Analysis is { TotalTracks: > 0 } a ? (double)a.AnalysedTracks / a.TotalTracks : 0;

    /// <summary>How often Home reads the analysis status while it is the page.</summary>
    internal static TimeSpan AnalysisPoll { get; set; } = TimeSpan.FromSeconds(10);
    /// <summary>The clock for the analysis' pauses (tests move it).</summary>
    internal static TimeProvider Clock { get; set; } = TimeProvider.System;

    /// <summary>When the status last said the analysis paused; null while it analyses.</summary>
    private DateTimeOffset? _idleSince;
    private bool _watchingAnalysis;

    /// <summary>The card's state on this server, as the device keeps it.</summary>
    private string? NoticeKey => Shell.Api is { } api ? ShellViewModel.Hash(api.Base.ToString()) : null;

    private AnalysisNoticeState NoticeState =>
        NoticeKey is { } k && Shell.Prefs.AnalysisNotices?.TryGetValue(k, out var s) == true ? s : new();

    private void SaveNoticeState(AnalysisNoticeState state)
    {
        if (NoticeKey is not { } k || state == NoticeState) return;
        var all = new Dictionary<string, AnalysisNoticeState>(Shell.Prefs.AnalysisNotices ?? new Dictionary<string, AnalysisNoticeState>()) { [k] = state };
        Shell.SavePrefs(Shell.Prefs with { AnalysisNotices = all });
    }

    /// <summary>A new status: whether the card shows, and what the device keeps.</summary>
    private void Analysed(SoundAnalysisStatusDto status)
    {
        var now = Clock.GetUtcNow();
        _idleSince = status.Analysing ? null : _idleSince ?? now;
        Analysis = status;
        var state = NoticeState;
        var result = AnalysisNotice.Decide(status, state, now - (_idleSince ?? now));
        SaveNoticeState(state with { Shown = result.Shown });
        AnalysisNoticeShows = result.Show;
    }

    /// <summary>
    /// Reads the status again every 10 s while Home is the page and tracks wait or analysis runs. An idle Home asks
    /// nothing more: a scan that saves tracks starts it again (<see cref="ScanSaved"/>).
    /// </summary>
    private async Task WatchAnalysis()
    {
        if (_watchingAnalysis) return;
        _watchingAnalysis = true;
        try
        {
            while (Shell.CurrentPage == this && !NoticeState.Closed && Analysis is { Analysing: true } or { RemainingTracks: > 0 })
            {
                await Task.Delay(AnalysisPoll);
                if (Shell.CurrentPage != this) return;
                await ReadAnalysis();
            }
        }
        finally
        {
            _watchingAnalysis = false;
        }
    }

    private async Task LoadAnalysis()
    {
        if (!IsAdmin || NoticeState.Closed) return;
        await ReadAnalysis();
        WatchAnalysis().Forget();
    }

    /// <summary>
    /// A scan saved tracks, or all of them: tracks may wait for analysis now. An idle Home reads the status again and
    /// watches it while they wait.
    /// </summary>
    internal void ScanSaved()
    {
        if (_watchingAnalysis || Shell.CurrentPage != this) return;
        LoadAnalysis().Forget();
    }

    /// <summary>One read of the status. The card is extra: Home goes on without it whatever went wrong.</summary>
    private async Task ReadAnalysis()
    {
        try
        {
            Analysed(await Api.SoundAnalysis());
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Guard.Log("sound analysis status", e);
        }
    }

    /// <summary>The card's ✕: it never shows again on this computer for this server.</summary>
    [RelayCommand]
    private void HideAnalysis()
    {
        SaveNoticeState(NoticeState with { Closed = true });
        AnalysisNoticeShows = false;
    }

    protected override async Task Load()
    {
        var recent = Api.RecentlyAddedAlbums();
        var most = Api.MostPlayedAlbums(RowCards);
        var forYou = Api.AlbumRecommendations(12);
        var playlists = Api.Playlists();
        var me = Api.Me();
        // Not played yet's own calls: optional, so a failure (or no cached answer offline) hides only that row.
        var all = Api.AllAlbums();
        var played = Api.RecentlyPlayed(100);
        var optional = Guard.Run(() => Task.WhenAll(all, played), "not played yet");
        await Task.WhenAll(recent, most, forYou, playlists, me);
        var recentAlbums = recent.Result;
        IsAdmin = me.Result.Role == UserRole.Admin;
        // A first scan waits, is held or runs: Home shows its card (and no "Add your music") and follows it.
        var scanning = recentAlbums.Count == 0 && IsAdmin && await Scanning();
        NoMusic = recentAlbums.Count == 0;
        if (scanning) StartFollowing();
        else Shell.Scans.ForgetFolders();
        LogFirstLoad();
        if (NoMusic)
        {
            Sections.Clear();
            return;
        }
        // The analysis card is extra: it loads beside the rows and never holds them up.
        Extras = LoadAnalysis();
        List<CardSection> sections = [];
        void Add(string title, IEnumerable<CardViewModel> cards, string? seeAll = null, Action? openAll = null)
        {
            var list = cards.ToList();
            if (list.Count > 0) sections.Add(new CardSection(title, list, seeAll, openAll));
        }
        var recentShown = recentAlbums.Take(RowCards).ToList();
        var mostShown = most.Result;
        Add("Recently added", recentShown.Select(a => Shell.AlbumCard(a)), "See all", () => Shell.GoAlbumsCommand.Execute(null));
        Add("Most played", mostShown.Select(a => Shell.AlbumCard(a)));
        var newToYou = forYou.Result.Select(r => r.Album).Where(a => recentAlbums.All(x => x.Id != a.Id)).ToList();
        sections.Add(new CardSection("New to you", newToYou.Select(a => Shell.AlbumCard(a)).ToList(),
            emptyLine: "Play a few albums. New music like them appears here."));
        // The first load shows these at once. Later ones wait for the rest, so no row goes away and comes back.
        if (Sections.Count == 0) Sections.ShowInstead(sections);
        if (await optional)
        {
            var shown = recentShown.Concat(mostShown).Concat(newToYou).Select(a => a.Id).ToHashSet();
            Add("Not played yet", NotPlayedYet(all.Result, played.Result, shown, Shell.SampleSeed).Select(a => Shell.AlbumCard(a)));
        }
        Add("Playlists", playlists.Result.Take(RowCards).Select(p =>
            new CardViewModel(p.Name, ModelExtensions.Count(p.TrackCount, "track"), null, Shell.Mosaic(p.Artworks), () => Shell.OpenPlaylist(p.Id, p.Name))
            {
                Target = new PlaylistTarget(p.Id, p.Name),
            }),
            "See all", () => Shell.GoPlaylistsCommand.Execute(null));
        Sections.ShowInstead(sections);
    }

    /// <summary>
    /// "Not played yet": up to 12 albums with a cover that aren't in the history's album entries or already on Home, in the
    /// order of a random key per album from <paramref name="seed"/>. The same seed keeps the order; a key per album
    /// keeps the others in place when one drops out.
    /// </summary>
    internal static IReadOnlyList<SimpleAlbumDto> NotPlayedYet(IReadOnlyList<SimpleAlbumDto> all, IReadOnlyList<RecentlyPlayedDto> history,
        IReadOnlySet<Guid> shown, int seed)
    {
        var played = history.Where(h => h.Kind == RecentlyPlayedKind.Album).Select(h => h.Id).ToHashSet();
        return all.Where(a => a.Artworks is not null && !played.Contains(a.Id) && !shown.Contains(a.Id))
            .OrderBy(a => HashCode.Combine(seed, a.Id)).ThenBy(a => a.Id).Take(RowCards).ToList();
    }

    private static int _loggedFirstLoad;

    /// <summary>The log's startup line for the first Home with an answer (how long a start takes until the library shows).</summary>
    private static void LogFirstLoad()
    {
        if (Interlocked.Exchange(ref _loggedFirstLoad, 1) == 0)
            Console.Error.WriteLine($"[Coral] startup: Home loaded at {(DateTime.Now - System.Diagnostics.Process.GetCurrentProcess().StartTime).TotalSeconds:0.00} s");
    }

    /// <summary>How often Home looks for the first albums of a scan.</summary>
    internal static TimeSpan ScanPoll { get; set; } = TimeSpan.FromSeconds(2);

    /// <summary>
    /// While a folder scans and the library is empty, Home reads the folders and the albums again: it loads again once
    /// albums are in, and stops when no scan waits or runs. Home shows its content meanwhile: the scan card, and no
    /// "Add your music" beside it.
    /// </summary>
    private async Task FollowFirstScan()
    {
        try
        {
            while (Shell.CurrentPage == this && NoMusic)
            {
                await Task.Delay(ScanPoll);
                if (Shell.CurrentPage != this) return;
                try
                {
                    if ((await Api.RecentlyAddedAlbums()).Count > 0)
                    {
                        Reload().Forget();
                        return;
                    }
                    // Only admins read the folders; everyone else follows the hub's card
                    if (IsAdmin ? !await Scanning() : Shell.Scans.Line is null) return;
                }
                // The server restarts for the GPU files (the held scan runs after it): Home waits for it to come back.
                // The card keeps what it said.
                catch (CoralApiException e) when (e.Unreachable && Shell.ServerRestarting)
                {
                    Console.Error.WriteLine($"[Coral] waiting for the scan while the server restarts: {e.Message}");
                }
            }
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] waiting for the scan: {e.Message}");
        }
    }

    /// <summary>
    /// A folder's scan is queued, held for the GPU answer, or runs. The server lists each from the moment it exists,
    /// with no time limit: a GPU download takes minutes, and Home never says "no music" meanwhile. The card shows
    /// what the folders show.
    /// </summary>
    private async Task<bool> Scanning()
    {
        var folders = await Api.MusicFolders();
        Shell.Scans.Folders(folders);
        return folders.Any(FolderScans.Busy);
    }

    /// <summary>The empty library's line: on this computer the user picks a folder here; a server's admin adds one there.</summary>
    public string AddMusicLine => Shell.UsesThisComputer
        ? "Choose the folder that has your music. Coral adds new files from it."
        : "Add the folder on the server that has your music. Coral adds new files from it.";

    [RelayCommand] private void OpenMusicFolders() => Shell.Navigate(new MusicFoldersPageViewModel(Shell));

    [RelayCommand] private void AddMusicFolder() => Shell.OpenAddMusic();
}

// MARK: Album

/// <summary>Album: Wash header, tracks, Sonically similar, More by.</summary>
public sealed partial class AlbumPageViewModel(ShellViewModel shell, Guid id) : PageViewModel(shell)
{
    public override bool HasSkeleton => true;
    public override NavSection Section => NavSection.Albums;
    public override Uri? LightingCover => Shell.AlbumArt(Id, "Medium");

    public Guid Id { get; private set; } = id;
    [ObservableProperty] private AlbumDto? _album;
    [ObservableProperty] private bool _favorited;

    public Uri? Cover => Shell.AlbumArt(Id, "Original");
    public string Title => Album?.Name ?? "";
    public string ArtistLine => Album?.ArtistLine() ?? "";
    /// <summary>A compilation's "Various Artists" isn't an artist, so it's plain text (no hand, no underline).</summary>
    public bool ArtistLinks => Album is { } a && !a.IsCompilation() && a.Artists.Any(x => !x.IsVariousArtists());
    /// <summary>Offline: "14 May 2021 · N of M tracks downloaded".</summary>
    public string Details => DetailsText(fullMonth: false);
    /// <summary>The start of <see cref="Details"/>, which gets shorter when the line doesn't fit; empty offline.</summary>
    public string DetailsGenre => Album is { } a && Download is not { Offline: true } ? MainGenre(a) ?? "" : "";
    /// <summary>The rest of <see cref="Details"/>, which stays whole: " · 14 May 2021 · 8 tracks · 39 min".</summary>
    public string DetailsAfterGenre => Details[DetailsGenre.Length..];
    /// <summary><see cref="Details"/> with the month's full name, for screen readers.</summary>
    public string SpokenDetails => DetailsText(fullMonth: true);

    private string DetailsText(bool fullMonth) => Album is not { } a ? ""
        : Download is { Offline: true } d
            ? ModelExtensions.DotLine(ReleaseDateText(a, fullMonth), $"{d.LocalCount} of {ModelExtensions.Count(a.Tracks.Count, "track")} downloaded")
            : DetailsLine(a, fullMonth);

    private static string ReleaseDateText(AlbumDto a, bool fullMonth) =>
        ReleaseDate.Of(a)?.Text(SystemCulture.Current, fullMonth) ?? "";

    private void DetailsChanged()
    {
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(DetailsGenre));
        OnPropertyChanged(nameof(DetailsAfterGenre));
        OnPropertyChanged(nameof(SpokenDetails));
    }

    public ObservableCollection<TrackRowViewModel> Tracks { get; } = [];
    public ObservableCollection<CardSection> Sections { get; } = [];

    /// <summary>The download circle and the page's offline state; null in embedded mode.</summary>
    public PageDownload? Download { get; private set; }

    public bool IsContext => Shell.Player.Context is { Kind: PlaybackContextKind.Album } c && c.Id == Id;
    /// <summary>Playback context: the page the queue was started from shows Pause while playing.</summary>
    public bool ShowsPause => IsContext && !Shell.Player.Paused;

    public override bool ShowsLibrary => true;

    /// <summary>
    /// The album, wherever its tracks are now: a new name or year in the tags makes it another album on the server,
    /// with another id, and the old one goes.
    /// </summary>
    private async Task<AlbumDto> Fetch()
    {
        try
        {
            return await Api.Album(Id);
        }
        catch (CoralApiException e) when (e.Status == System.Net.HttpStatusCode.NotFound && Tracks.Count > 0)
        {
            var mine = Tracks.Select(t => t.Track.Id).ToHashSet();
            var now = (await Api.AllTracks()).Where(t => mine.Contains(t.Id)).GroupBy(t => t.Album.Id).MaxBy(g => g.Count());
            if (now is null) throw;
            var album = await Api.Album(now.Key);
            Id = album.Id;
            Download = null;
            OnPropertyChanged(nameof(Cover));
            Relight();
            return album;
        }
    }

    /// <summary>"This looks like a mix.": long tracks that have no tracklist yet; null without any.</summary>
    [ObservableProperty] private MixOfferViewModel? _offer;
    /// <summary>"Finding the tracks in this mix.", while Coral does, then "Scan complete."</summary>
    [ObservableProperty] private MixWorkViewModel? _mixWork;

    private void RefreshOffer()
    {
        var ids = Tracks.Select(t => t.Track.Id).Where(Shell.IsOffered).ToList();
        if (!ids.SequenceEqual(Offer?.TrackIds ?? [])) Offer = ids.Count > 0 ? new MixOfferViewModel(Shell, ids) : null;
        MixWork = MixWorkViewModel.For(Shell, Tracks.Select(t => t.Track.Id).ToList());
    }

    [RelayCommand] private void OpenCover() => DropCover(null);

    /// <summary>Opens the cover, with a picture dropped on it.</summary>
    public void DropCover(Func<Task<Stream?>>? dropped)
    {
        if (Album is { } a) Shell.OpenCover(a, dropped);
    }

    private bool _hooked;
    private CardSection? _similar, _moreBy;

    protected override async Task Load()
    {
        var album = await Fetch();
        Shell.CoverSeen(album);
        Album = album;
        OnPropertyChanged(nameof(Cover));
        Relight();
        Favorited = Shell.IsFavourite(Id, album.Favorited);
        if (Shell.HasDownloads && Download is null)
        {
            Download = new PageDownload(Shell.Downloads, Services.DownloadScope.Album, Id, () => Shell.DownloadAlbum(Album!),
                () => Shell.StopDownload(Services.DownloadScope.Album, Id), () => Ordered)
            {
                OfflineClick = Shell.ShowOfflineDownload,
            };
            Download.Changed += DetailsChanged;
            OnPropertyChanged(nameof(Download));
        }
        var tracks = album.Tracks.AlbumOrder();
        var compilation = album.IsCompilation();
        // No disc tag (0) counts as disc 1, as on the server and in AlbumOrder.
        static int Disc(SimpleTrackDto t) => Math.Max(t.DiscNumber, 1);
        var discs = tracks.Select(Disc).Distinct().Count() > 1;
        List<TrackRowViewModel> rows = [];
        for (var i = 0; i < tracks.Count; i++)
        {
            var index = i;
            var newDisc = discs && (i == 0 || Disc(tracks[i]) != Disc(tracks[i - 1]));
            rows.Add(new TrackRowViewModel(tracks[i], i, compilation ? tracks[i].ArtistLine() : null, null, () => PlayAt(index))
            {
                // An untagged track (0) shows no number.
                Number = tracks[i].TrackNumber > 0 ? tracks[i].TrackNumber.ToString() : "",
                // Only when the tracks have more than one distinct disc number; play order is unchanged.
                DiscHeader = newDisc ? $"Disc {Disc(tracks[i])}" : null,
            });
        }
        Tracks.ShowInstead(rows);
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(ArtistLine));
        OnPropertyChanged(nameof(ArtistLinks));
        RefreshOffer();
        // The tracks are in: Play/Shuffle and the offline details line count what's on this computer.
        Download?.Refresh();
        DetailsChanged();
        PlayerChanged();
        if (!_hooked)
        {
            _hooked = true;
            Shell.MixesChanged += RefreshOffer;
            Shell.Player.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(Player.Paused) or nameof(Player.Context)) OnPropertyChanged(nameof(ShowsPause));
            };
        }

        // The header and tracks are the page: it counts as loaded now. The sections below the tracks arrive when they
        // do (the similarity search can be slow), Sonically similar first whichever comes back first.
        Extras = Task.WhenAll(AddSimilar(), AddMoreBy(album));
    }

    private async Task AddSimilar()
    {
        try
        {
            var similar = await Api.RecommendationsForAlbum(Id);
            var cards = similar.Where(r => r.Album.Id != Id).Select(r => Shell.AlbumCard(r.Album)).ToList();
            _similar = cards.Count > 0 ? new CardSection("Sonically similar", cards) { ServerOnly = true } : null;
            ShowSections();
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] similar: {e.Message}");
        }
    }

    /// <summary>Sonically similar first. More by gets the rule above it then (it hides with Sonically similar offline).</summary>
    private void ShowSections()
    {
        if (_moreBy is not null) _moreBy.RuleAbove = _similar is not null;
        Sections.ShowInstead(new[] { _similar, _moreBy }.OfType<CardSection>().ToList());
    }

    /// <summary>
    /// "More by &lt;artist&gt;" (as on iOS): the main artist's other releases, at most 4, with See discography.
    /// Not for compilations.
    /// </summary>
    private async Task AddMoreBy(AlbumDto album)
    {
        if (album.IsCompilation() || album.Artists.Count == 0)
        {
            _moreBy = null;
            ShowSections();
            return;
        }
        var artist = album.Artists[0];
        try
        {
            var a = await Api.Artist(artist.Id);
            var others = a.Releases.Where(r => r.Id != album.Id).NewestFirst().ThenBy(r => r.Name, Grid.Text).Take(4)
                .Select(r => Shell.AlbumCard(r, r.TypeAndYear())).ToList();
            _moreBy = others.Count > 0
                ? new CardSection($"More by {artist.Name}", others, "See discography", () => Shell.OpenArtist(artist.Id, artist.Name, atDiscography: true))
                : null;
            ShowSections();
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] more by: {e.Message}");
        }
    }

    /// <summary>"Drum & Bass · 14 May 2021 · 8 tracks · 39 min"; the genre leads when more than half the tracks share it.</summary>
    internal static string DetailsLine(AlbumDto album, bool fullMonth = false)
    {
        var parts = new List<string>();
        if (MainGenre(album) is { } genre) parts.Add(genre);
        if (ReleaseDateText(album, fullMonth) is { Length: > 0 } date) parts.Add(date);
        parts.Add(ModelExtensions.Count(album.Tracks.Count, "track"));
        parts.Add(ModelExtensions.Length(album.Tracks.Sum(t => t.DurationInSeconds)));
        return string.Join(" · ", parts);
    }

    /// <summary>The genre more than half the tracks share, or null.</summary>
    private static string? MainGenre(AlbumDto album)
    {
        var genre = album.Tracks.Select(t => FirstGenre(t.Genre?.Name)).OfType<string>().GroupBy(g => g).MaxBy(g => g.Count());
        return genre is not null && genre.Count() * 2 > album.Tracks.Count ? genre.Key : null;
    }

    /// <summary>
    /// A multi-value genre tag counts as its first value: cut at the first ';', '/' or ',' and trimmed,
    /// until every server splits genre tags itself.
    /// </summary>
    internal static string? FirstGenre(string? genre)
    {
        if (genre is null) return null;
        var cut = genre.IndexOfAny([';', '/', ',']);
        var first = (cut < 0 ? genre : genre[..cut]).Trim();
        return first.Length > 0 ? first : null;
    }

    private IReadOnlyList<SimpleTrackDto> Ordered => Tracks.Select(t => t.Track).ToList();
    private PlaybackContext Ctx => new(PlaybackContextKind.Album, Id);

    private void PlayAt(int i) => Shell.Play(Ordered, i, Ctx);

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
        else
        {
            Shell.Player.Shuffle = false;
            PlayAt(0);
        }
    }

    [RelayCommand]
    private void ShufflePlay()
    {
        if (!NothingToPlay()) Shell.Player.ShufflePlay(Ordered.Select(t => new QueueItem(t, null)).ToList(), Ctx);
    }

    [RelayCommand]
    private async Task ToggleFavorite()
    {
        var want = !Favorited;
        Favorited = want;
        Shell.NoteFavourite(Id, want);
        await Shell.Guarded(() => Api.SetFavoriteAlbum(Id, want), () => { Favorited = !want; Shell.NoteFavourite(Id, !want); });
    }

    /// <summary>The artist line: one artist opens; 2+ album artists open the artist chooser; compilations don't link.</summary>
    [RelayCommand]
    private void OpenArtist()
    {
        if (ArtistLinks) Shell.ChooseArtist(Album!.Artists.Where(x => !x.IsVariousArtists()).ToList());
    }

    public override void PlayerChanged()
    {
        var current = Shell.Player.Current?.Track.Id;
        foreach (var row in Tracks) row.IsPlaying = IsContext && row.Track.Id == current;
        OnPropertyChanged(nameof(ShowsPause));
    }
}

// MARK: Artist

/// <summary>Artist: person-glyph tile, Releases, Your most played (two columns), Appears on.</summary>
public sealed partial class ArtistPageViewModel(ShellViewModel shell, Guid id, string name) : PageViewModel(shell)
{
    public override double WashHeight => 600;
    /// <summary>No artist pictures: the Wash takes the newest release's colour, in an even gradient.</summary>
    public override bool EvenWash => true;
    /// <summary>Back from an album: the same view, type, sort and scroll position.</summary>
    public override bool KeepsPlace => true;
    public override Uri? LightingCover => _newest is { } a ? Shell.AlbumArt(a.Id, "Medium") : null;
    public override bool HasSkeleton => true;
    public override NavSection Section => NavSection.Artists;
    public Guid Id { get; } = id;
    /// <summary>Opened at the Discography heading (the album page's See discography), once its releases show.</summary>
    public bool AtDiscography { get; set; }
    [ObservableProperty] private string _name = name;
    [ObservableProperty] private bool _favorited;
    /// <summary>"2 albums · 26 EPs · 27 singles": the artist's own releases.</summary>
    [ObservableProperty] private string _counts = "";
    private SimpleAlbumDto? _newest;
    private PlaybackContext Ctx => new(PlaybackContextKind.Artist, Id, Name);
    /// <summary>The discography: every type of release under its heading (All), or one type.</summary>
    public ObservableCollection<ArtistReleaseSection> Releases { get; } = [];
    public ObservableCollection<DiscographyFilter> Filters { get; } = [];
    public bool HasFilters => Filters.Count > 0;
    public bool HasReleases => Releases.Count > 0;
    /// <summary>Types 72 apart in the list, where the last release brings them; 48 in the grid, where the last card row brings 24.</summary>
    public Avalonia.Thickness TypeGap => new(0, 0, 0, ListView ? 0 : 24);
    /// <summary>The sections were made again for a pick, the sort, the view or the width (never while the artist
    /// loads): the page keeps the pills where they are.</summary>
    public event Action? Regrouped;
    private bool _loading;
    /// <summary>Card columns: covers 180 wide at least.</summary>
    [ObservableProperty] private int _gridColumns = 6;
    public ObservableCollection<TrackRowViewModel> MostPlayedLeft { get; } = [];
    public ObservableCollection<TrackRowViewModel> MostPlayedRight { get; } = [];
    public bool HasMostPlayed => MostPlayedLeft.Count > 0;
    private List<SimpleTrackDto> _mostPlayed = [];
    private ArtistDto? _artist;
    /// <summary>The artist's tracks that are in Mixes.</summary>
    private IReadOnlyList<TrackDto> _mixes = [];
    private readonly MixRows _mixRows = new(shell);
    private string? _filter;
    private string? _shown;
    /// <summary>Releases per request of the discography.</summary>
    internal const int DiscographyPageSize = 20;
    /// <summary>The request page each release is on: the server lists them by type, each type newest first.</summary>
    private Dictionary<Guid, int> _pageOf = [];
    /// <summary>The pages asked for, by number. Only the UI thread reads and writes it.</summary>
    private readonly Dictionary<int, Task<IReadOnlyList<AlbumDto>?>> _pages = [];
    /// <summary>The server has no discography request.</summary>
    private bool _noPages;

    public override bool ShowsLibrary => true;
    public override IReadOnlyList<string> SortOrders => ["Newest", "Oldest", "Title"];
    public override bool HasViewSwitch => true;

    private bool _viewSet;
    private bool _hooked;

    protected override async Task Load()
    {
        // The list (every release with its tracks) is the default; the grid is the compact view. The choice is remembered.
        if (!_viewSet) { ListView = !Shell.Prefs.ArtistGrid; _viewSet = true; }
        if (!_hooked)
        {
            // Pause and Play elsewhere (the player bar, a key) show on the releases' circles.
            _hooked = true;
            Shell.Player.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(Player.Paused) or nameof(Player.Context)) PlayerChanged();
            };
            Shell.MixesChanged += _mixRows.Relink;
        }
        // The first releases' tracks come with the artist, in one wait. A refresh asks again.
        _pages.Clear();
        if (!_noPages) _pages[0] = LoadPage(0);
        IReadOnlyList<TrackDto> allMixes = [];
        var mixes = Guard.Run(async () => allMixes = await Shell.MixTracks(), "the artist's mixes");
        var artist = await Api.Artist(Id);
        await mixes;
        _mixes = allMixes.Where(m => m.Artists.Any(a => a.Id == Id)).ToList();
        _artist = artist;
        Name = artist.Name;
        Favorited = Shell.IsFavourite(Id, artist.Favorited);
        var groups = Discography.Groups(artist);
        var types = WithoutMixes(groups).Select(g => g.Title).Concat(_mixes.Count > 0 ? [Mixes] : []).ToList();
        _pageOf = [];
        foreach (var release in groups.SelectMany(g => Discography.Newest(g.Albums))) _pageOf.TryAdd(release.Id, _pageOf.Count / DiscographyPageSize);
        int Count(string title) => groups.FirstOrDefault(g => g.Title == title)?.Albums.Count ?? 0;
        Counts = string.Join(" · ", new[] { ModelExtensions.Count(Count("Albums"), "album"), ModelExtensions.Count(Count("EPs"), "EP"),
            ModelExtensions.Count(Count("Singles"), "single") }.Where(x => !x.StartsWith("0 ")));
        _newest = Discography.Newest(artist.Releases).FirstOrDefault();
        Relight();
        Filters.Clear();
        if (types.Count >= 2)
            foreach (var title in types.Prepend("All")) Filters.Add(new DiscographyFilter(title, Pick) { IsSelected = title == (_filter ?? "All") });
        OnPropertyChanged(nameof(HasFilters));
        _loading = true;
        try { Resort(); }
        finally { _loading = false; }
        try
        {
            var most = await Api.MostPlayedArtistTracks(Id, 10);
            _mostPlayed = most.Data.Select(p => p.Track.Simple()).ToList();
            var rows = _mostPlayed.Select((t, i) =>
                new TrackRowViewModel(t, i, t.Album.Name, Shell.AlbumArt(t.Album.Id), () => Shell.Play(_mostPlayed, i, Ctx))).ToList();
            MostPlayedLeft.ShowInstead(rows.Take(5).ToList());
            MostPlayedRight.ShowInstead(rows.Skip(5).ToList());
            OnPropertyChanged(nameof(HasMostPlayed));
            PlayerChanged();
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] most played: {e.Message}");
        }
    }

    /// <summary>The last type: the artist's mixes, wherever they were released.</summary>
    private const string Mixes = "Mixes";

    /// <summary>A release with nothing but mixes shows under Mixes only.</summary>
    private List<ReleaseGroup> WithoutMixes(IEnumerable<ReleaseGroup> groups)
    {
        var mixes = _mixes.CountBy(m => m.Album.Id).ToDictionary();
        return groups.Select(g => g with { Albums = g.Albums.Where(a => !mixes.TryGetValue(a.Id, out var n) || n < (a.TrackCount ?? int.MaxValue)).ToList() })
            .Where(g => g.Albums.Count > 0).ToList();
    }

    /// <summary>A mix as a cover: it opens its tracklist, or its album when it has none.</summary>
    private CardViewModel MixCard(TrackDto m) =>
        new(m.Title, ModelExtensions.Length(m.DurationInSeconds), Shell.Art(m.Album.Artworks) ?? Shell.AlbumArt(m.Album.Id, "Medium"), null, () =>
        {
            if (Shell.MixStateOf(m.Id) is null) Shell.OpenAlbum(m.Album.Id);
            else Shell.OpenMix(m.Id);
        }) { Target = new TrackTarget(m.Simple()) };

    private void Pick(DiscographyFilter f)
    {
        var filter = f.Title == "All" ? null : f.Title;
        if (filter == _filter) return;
        _filter = filter;
        foreach (var x in Filters) x.IsSelected = x == f;
        Resort();
    }

    /// <summary>
    /// A release with its tracks, for its block in the list: it asks for the whole page of 20 releases it is on, so the
    /// blocks after it come with the same request. A server without the discography request, or a release that is on
    /// no page (the library changed), loads the album on its own.
    /// </summary>
    internal async Task<AlbumDto> Release(Guid id)
    {
        if (!_noPages && _pageOf.TryGetValue(id, out var number))
        {
            if (!_pages.TryGetValue(number, out var page)) _pages[number] = page = LoadPage(number);
            var albums = await page;
            // A page that failed is asked for again the next time.
            if (albums is null && _pages.TryGetValue(number, out var now) && now == page) _pages.Remove(number);
            if (albums?.FirstOrDefault(a => a.Id == id) is { } found) return found;
        }
        return await Api.Album(id);
    }

    /// <summary>A page of releases with their tracks; null when it failed.</summary>
    private async Task<IReadOnlyList<AlbumDto>?> LoadPage(int number)
    {
        try { return (await Api.Discography(Id, number * DiscographyPageSize, DiscographyPageSize))?.Data ?? []; }
        catch (Exception e)
        {
            Guard.Log($"discography page {number}", e);
            // An older server has no such request (404): each release loads on its own from now on.
            if ((e as CoralApiException)?.Status == System.Net.HttpStatusCode.NotFound) _noPages = true;
            return null;
        }
    }

    /// <summary>A block came near the window: its tracks load once. A failure shows on the block, with Try again.</summary>
    internal async Task LoadBlock(ReleaseTracksViewModel block)
    {
        // Asked for at every scroll: the tracks are there, and the player's changes reach them on their own
        if (block.Rows.Count > 0) return;
        try { await block.Load(); PlayerChanged(); }
        catch (Exception e) { Guard.Log($"release {block.Title}", e); }
    }

    public override void Resort()
    {
        if (_viewSet && Shell.Prefs.ArtistGrid == ListView) Shell.SavePrefs(Shell.Prefs with { ArtistGrid = !ListView });
        if (_artist is null) return;
        var groups = WithoutMixes(Discography.Groups(_artist));
        var mixes = _filter is null or Mixes ? MixRows.Ordered(_mixes, CurrentSort).ToList() : [];
        var types = groups.Count + (_mixes.Count > 0 ? 1 : 0);
        var columns = GridColumnsFor(Shell.ContentWidth);
        // A refresh with nothing new keeps every section, block and card, so nothing on screen moves or loads again.
        var key = string.Join("|", groups.Where(g => _filter is null || g.Title == _filter)
            .Select(g => $"{g.Title}:{string.Join(",", Ordered(g.Albums).Select(a => $"{a.Id}/{a.Name}/{a.ReleaseYear}"))}")
            .Prepend($"{ListView}/{_filter}/{CurrentSort}/{columns}/{types}").Concat(mixes.Select(m => $"{m.Id}/{m.Title}")));
        if (key == _shown && Releases.Count > 0) return;
        _shown = key;
        List<ArtistReleaseSection> sections = [];
        foreach (var group in groups.Where(g => _filter is null || g.Title == _filter))
        {
            var sorted = Ordered(group.Albums).ToList();
            var own = group.Title is "Albums" or "EPs" or "Singles";
            // Own releases sit under their type's heading, so their line starts with the year.
            string? By(SimpleAlbumDto a) => own ? null : a.Type == AlbumType.Compilation ? "Compilation" : a.ArtistLine();
            var title = group.Title;
            List<object> rows = [];
            var cut = false;
            if (ListView)
            {
                foreach (var a in sorted)
                {
                    var block = new ReleaseTracksViewModel(Shell, a, Id, By(a), Release);
                    rows.Add(block);
                }
            }
            else
            {
                // In All, a long type shows its first two rows, then See all.
                cut = _filter is null && types > 1 && sorted.Count > columns * 2;
                var shown = cut ? sorted.Take(columns * 2) : sorted;
                var cards = shown.Select(a => Shell.AlbumCard(a, own ? (a.ReleaseYear > 0 ? $"{a.ReleaseYear}" : "") : null)).ToList();
                rows.AddRange(cards.Chunk(columns).Select(c => new ArtistCardRow(c)));
            }
            sections.Add(new ArtistReleaseSection(title, _filter is null, cut, rows, () => Pick(Filters.First(f => f.Title == title))));
        }
        if (mixes.Count > 0)
        {
            var cut = !ListView && _filter is null && types > 1 && mixes.Count > columns * 2;
            _mixRows.Show(ListView ? mixes : []);
            IReadOnlyList<object> rows = ListView ? [_mixRows]
                : (cut ? mixes.Take(columns * 2) : mixes).Select(MixCard).Chunk(columns).Select(c => new ArtistCardRow(c)).ToList();
            sections.Add(new ArtistReleaseSection(Mixes, _filter is null, cut, rows, () => Pick(Filters.First(f => f.Title == Mixes))));
        }
        OnPropertyChanged(nameof(TypeGap));
        Releases.Clear();
        foreach (var s in sections) Releases.Add(s);
        OnPropertyChanged(nameof(HasReleases));
        GridColumns = columns;
        if (!_loading) Regrouped?.Invoke();
    }

    private IEnumerable<SimpleAlbumDto> Ordered(IEnumerable<SimpleAlbumDto> r) => Discography.Ordered(r, CurrentSort);

    /// <summary>Covers 180 wide at least, 24 apart, inside the 32 gutters, as the web's auto-fill: one column in a
    /// content column as narrow as 420.</summary>
    internal static int GridColumnsFor(double contentWidth) => Math.Max(1, (int)((contentWidth - 2 * 32 + 24) / (180 + 24)));

    /// <summary>A dragged bar: the grid takes the columns the new width holds (the list has no columns).</summary>
    public override void WidthChanged()
    {
        if (!ListView && GridColumnsFor(Shell.ContentWidth) != GridColumns) Resort();
    }

    /// <summary>
    /// Every track of the artist's releases, newest release first. An artist with no releases of their own plays what
    /// the page shows (Featured in, Appears in…), in its order, at most 30 releases.
    /// </summary>
    private async Task<IReadOnlyList<SimpleTrackDto>> AllTracks()
    {
        if (_artist is null) return [];
        IEnumerable<SimpleAlbumDto> list = _artist.Releases.Count > 0
            ? _artist.Releases.NewestFirst().ThenBy(r => r.Name, Grid.Text)
            : Discography.Groups(_artist).Where(g => _filter is null || g.Title == _filter).SelectMany(g => Ordered(g.Albums)).Take(30);
        var albums = await Task.WhenAll(list.Select(r => Release(r.Id)));
        return albums.SelectMany(a => a.Tracks.AlbumOrder()).ToList();
    }

    // The albums come from the server: a failure shows its toast, and the queue stays as it was.
    [RelayCommand]
    private Task Play() => Shell.PlayFromServer(AllTracks, 0, Ctx, shuffleOff: true);

    [RelayCommand]
    private Task ShufflePlay() => Shell.PlayFromServer(AllTracks, 0, Ctx, shuffleOff: false, shuffle: true);

    [RelayCommand]
    private async Task ToggleFavorite()
    {
        var want = !Favorited;
        Favorited = want;
        Shell.NoteFavourite(Id, want);
        await Shell.Guarded(() => Api.SetFavoriteArtist(Id, want), () => { Favorited = !want; Shell.NoteFavourite(Id, !want); });
    }

    public override void PlayerChanged()
    {
        var current = Shell.Player.Current?.Track.Id;
        var releases = Releases.SelectMany(s => s.Rows.OfType<ReleaseTracksViewModel>()).ToList();
        foreach (var row in MostPlayedLeft.Concat(MostPlayedRight).Concat(releases.SelectMany(r => r.Rows))) row.IsPlaying = row.Track.Id == current;
        foreach (var release in releases) release.PlayerChanged();
        _mixRows.PlayerChanged();
    }
}

// MARK: Playlists

public sealed partial class LibraryCard(string title, string? detail, string icon, bool accent, Action open) : ObservableObject, IInPlace<LibraryCard>
{
    public string Title { get; } = title;
    public bool Become(LibraryCard next)
    {
        Detail = next.Detail;
        return Title == next.Title;
    }
    [ObservableProperty] private string? _detail = detail;
    public string Icon { get; } = icon;
    public bool Accent { get; } = accent;

    /// <summary>Offline, none of its tracks downloaded (Recently played, Tracks, Mixes): .4, and a click says why.</summary>
    [ObservableProperty] private bool _dimmed;
    public Action? Blocked { get; init; }

    /// <summary>Tracks and Mixes: the sidebar has their rows, so the cards show only with the rail (which has neither).</summary>
    public bool SidebarRow { get; init; }

    [RelayCommand]
    private void Open()
    {
        if (Dimmed && Blocked is not null) Blocked();
        else open();
    }
}

/// <summary>Playlists: Favourites / Recently played / Tracks cards, then Your playlists.</summary>
public sealed partial class PlaylistsPageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override string Heading => "Playlists";
    public override NavSection Section => NavSection.Playlists;
    public override bool HasWash => false;
    public ObservableCollection<LibraryCard> Library { get; } = [];
    public ObservableCollection<CardViewModel> Playlists { get; } = [];
    private IReadOnlyList<PlaylistSummaryDto> _playlists = [];

    /// <summary>The sort menu (Recently changed, Recently added, Name) and the "New playlist" pill.</summary>
    public override IReadOnlyList<string> SortOrders => ["Recently changed", "Recently added", "Name"];
    /// <summary>With no playlists, the New playlist row is the only call to action (no sort, no pill).</summary>
    public override bool HasNewPlaylist => !NoPlaylists;
    public override bool HasSort => !NoPlaylists;
    public override string? FilterKey => "Playlists";

    public override void Resort()
    {
        IEnumerable<PlaylistSummaryDto> sorted = CurrentSort switch
        {
            "Recently added" => _playlists.OrderByDescending(p => p.CreatedAt),
            "Name" => _playlists.OrderBy(p => p.Name, Grid.Text),
            _ => _playlists.OrderByDescending(p => p.UpdatedAt),
        };
        Playlists.ShowInstead(sorted.Where(p => Shows(new PlaylistTarget(p.Id, p.Name))).Select(p =>
            new CardViewModel(p.Name, ModelExtensions.Count(p.TrackCount, "track"), null, Shell.Mosaic(p.Artworks), () => Shell.OpenPlaylist(p.Id, p.Name))
            {
                Target = new PlaylistTarget(p.Id, p.Name),
            }).ToList());
        FilterResult(Playlists.Count, _playlists.Count, "playlists");
    }

    public override bool ShowsLibrary => true;

    protected override async Task Load()
    {
        var summary = Api.FavoritesSummary();
        var playlists = Api.Playlists();
        var tracks = Api.Search("", SearchType.Tracks, 1);
        var counted = Guard.Run(() => tracks, "count the tracks");
        await Task.WhenAll(summary, playlists);
        var s = summary.Result;
        var favourites = new LibraryCard("Favourites",
            $"{ModelExtensions.Count(s.Tracks, "track")} · {ModelExtensions.Count(s.Albums, "album")} · {ModelExtensions.Count(s.Artists, "artist")}",
            Theme.Icons.Heart, true, () => Shell.GoFavouritesCommand.Execute(null));
        var recent = new LibraryCard("Recently played", null, Theme.Icons.Clock, false, () => Shell.GoRecentlyPlayedCommand.Execute(null))
        {
            Blocked = Shell.ShowNothingDownloaded,
        };
        int? total = await counted ? tracks.Result.TotalTracks : null;
        var tracksCard = new LibraryCard("Tracks", total is { } n ? ModelExtensions.Count(n, "track") : null, Theme.Icons.Note, false, () => Shell.GoTracksCommand.Execute(null))
        {
            Blocked = Shell.ShowNothingDownloaded,
            SidebarRow = true,
        };
        var mixesCard = new LibraryCard("Mixes", null, Theme.Icons.Waveform, false, () => Shell.GoMixesCommand.Execute(null))
        {
            Blocked = Shell.ShowNothingDownloaded,
            SidebarRow = true,
        };
        Library.ShowInstead([favourites, recent, tracksCard, mixesCard]);
        (_recent, _tracksCard, _mixesCard) = (Library[1], Library[2], Library[3]);
        _recentPlays = null;
        await Guard.Run(async () => _recentPlays = await Api.RecentlyPlayed(100), "recently played");
        if (!_hooked)
        {
            _hooked = true;
            Shell.Downloads.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(Services.DownloadStore.Offline) or nameof(Services.DownloadStore.Version)) DimLibrary();
            };
        }
        DimLibrary();
        _playlists = playlists.Result;
        NoPlaylists = _playlists.Count == 0;
        Resort();
    }

    /// <summary>None yet: a "New playlist" row and how else to make one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNewPlaylist), nameof(HasSort))]
    private bool _noPlaylists;

    private LibraryCard? _recent, _tracksCard, _mixesCard;
    private IReadOnlyList<RecentlyPlayedDto>? _recentPlays;
    private bool _hooked;

    /// <summary>
    /// Offline (same as iOS): Favourites, Recently played, Tracks and Mixes stay listed; all but Favourites grey
    /// out when none of their tracks is downloaded. Unknown recents (never cached) count as nothing downloaded only
    /// when nothing at all is.
    /// </summary>
    private void DimLibrary()
    {
        var store = Shell.Downloads;
        var anyLocal = store.LocalTracks().Any();
        if (_tracksCard is not null) _tracksCard.Dimmed = store.Offline && !anyLocal;
        if (_mixesCard is not null) _mixesCard.Dimmed = store.Offline && !anyLocal;
        if (_recent is not null)
            _recent.Dimmed = store.Offline && (_recentPlays is { } plays
                ? !plays.Any(r => store.HasLocal(r.Kind == RecentlyPlayedKind.Playlist ? Services.DownloadScope.Playlist : Services.DownloadScope.Album, r.Id))
                : !anyLocal);
    }
}

// MARK: Search

public enum SearchFilter { All, Tracks, Albums, Artists }

/// <summary>A 52px Recent searches row: 40px art (a round person tile for artists), the name, its kind, and × on hover.</summary>
public sealed partial class RecentSearchRowViewModel(RecentSearch item, Uri? cover, MenuTarget? target, Action open, Action remove)
{
    public RecentSearch Item { get; } = item;
    public string Title => Item.Title;
    public string Subtitle => Item.Subtitle;
    public Uri? Cover { get; } = cover;
    public bool IsArtist => Item.Kind == RecentSearchKind.Artist;
    /// <summary>The item's own menu (right-click, Shift+F10) and the offline grey.</summary>
    public MenuTarget? Target { get; } = target;
    public string RemoveName => $"Remove {Item.Title}";

    [RelayCommand] private void Open() => open();
    [RelayCommand] private void Remove() => remove();
}

/// <summary>
/// Search: pills All / Tracks / Albums / Artists. All is a short overview: Top result (a track plays, others open), 4
/// tracks, a row of albums and a row of artists. A filter lists every match, loaded as it scrolls (<see cref="SearchMatches"/>).
/// </summary>
public sealed partial class SearchPageViewModel : PageViewModel
{
    public SearchPageViewModel(ShellViewModel shell) : base(shell)
    {
        Shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Offline)) OfflineChanged();
        };
    }

    public override NavSection Section => NavSection.Search;

    public override bool HasWash => false;
    public override string? FilterKey => "Search";

    public override bool KeepsPlace => true;

    /// <summary>Downloaded only changed: search again.</summary>
    public override void Resort()
    {
        Forget();
        Run().Forget();
    }

    /// <summary>All's rows of cards and See all follow the columns, with no new search.</summary>
    public override void ColumnsChanged()
    {
        OnPropertyChanged(nameof(ShownAlbums));
        OnPropertyChanged(nameof(MoreAlbums));
        OnPropertyChanged(nameof(ShownArtists));
        OnPropertyChanged(nameof(MoreArtists));
    }
    [ObservableProperty] private string _query = "";
    [ObservableProperty] private SearchFilter _filter = SearchFilter.All;
    [ObservableProperty] private SearchTopResult? _top;
    /// <summary>The empty field shows what was opened from search, newest first.</summary>
    public ObservableCollection<RecentSearchRowViewModel> Recent { get; } = [];
    public ObservableCollection<TrackRowViewModel> Tracks { get; } = [];
    public ObservableCollection<CardViewModel> Albums { get; } = [];
    public ObservableCollection<CardViewModel> Artists { get; } = [];
    private CancellationTokenSource? _cts;
    private List<SimpleTrackDto> _tracks = [];

    private bool Empty => Query.Trim().Length == 0;
    /// <summary>The pills belong to results; the empty field shows Recent searches (or its empty line) alone.</summary>
    public bool ShowPills => !Empty;
    public bool ShowRecent => Empty && Recent.Count > 0;
    public bool ShowNoRecent => Empty && Recent.Count == 0;
    private bool All => Filter == SearchFilter.All;
    public bool ShowTop => All && Top is not null;
    public bool ShowTracks => All && Tracks.Count > 0;
    /// <summary>The Top result and Tracks row: shown when either has something (a Top result can be all there is).</summary>
    public bool ShowTopRow => ShowTop || ShowTracks;
    public bool ShowAlbums => All && Albums.Count > 0;
    public bool ShowArtists => All && Artists.Count > 0;
    /// <summary>All shows 4 tracks beside the Top result, one row of albums and one of artists. See all shows when there are more.</summary>
    public IEnumerable<TrackRowViewModel> ShownTracks => Tracks.Take(4);
    public IReadOnlyList<CardViewModel> ShownAlbums => Albums.Take(Shell.CardColumns).ToList();
    public IReadOnlyList<CardViewModel> ShownArtists => Artists.Take(Shell.CardColumns).ToList();
    public bool MoreTracks => _totals.Tracks > 4;
    public bool MoreAlbums => _totals.Albums > Shell.CardColumns;
    public bool MoreArtists => _totals.Artists > Shell.CardColumns;
    private sealed record Totals(int Tracks, int Albums, int Artists);
    private Totals _totals = new(0, 0, 0);

    // MARK: A filter's list

    /// <summary>A filter's matches: a track row or a card for every one.</summary>
    public ObservableCollection<TrackRowViewModel> MatchRows { get; } = [];
    public ObservableCollection<CardViewModel> MatchCards { get; } = [];
    private SearchMatches? _matches;

    /// <summary>"8,910 tracks" under the pills; empty without a list.</summary>
    public string CountLine => All || _matches is not { Count: > 0 } m ? ""
        : ModelExtensions.Count(m.Count, m.Type switch { SearchType.Tracks => "track", SearchType.Albums => "album", _ => "artist" });
    /// <summary>Under the count while the list is the last answer saved here.</summary>
    public bool ShowSaved => CountLine.Length > 0 && Shell.Offline && !DownloadedOnly;

    /// <summary>The list starts at the top again (another text or filter).</summary>
    public event Action? ToTop;
    /// <summary>The rows on screen show another load: the view asks for their pages again (<see cref="Shown"/>).</summary>
    public event Action? RowsReplaced;

    private SearchType Type => Filter switch
    {
        SearchFilter.Tracks => SearchType.Tracks,
        SearchFilter.Albums => SearchType.Albums,
        SearchFilter.Artists => SearchType.Artists,
        _ => SearchType.All,
    };

    /// <summary>A row or card of the list was shown: load its page if it isn't here.</summary>
    public void Shown(int i)
    {
        if (_matches is { } m && m.PageFor(i) is { } page) LoadPage(m, page).Forget();
    }

    private async Task LoadPage(SearchMatches m, int page)
    {
        try
        {
            var r = await Api.SearchPage(m.Query, m.Type, page * SearchMatches.PageSize, SearchMatches.PageSize);
            // Another search took over meanwhile.
            if (m != _matches) return;
            var n = m.Fill(page, SearchMatch.From(r, m.Type));
            for (var i = page * SearchMatches.PageSize; n > 0; i++, n--) ShowMatch(i);
            PlayerChanged();
        }
        catch (Exception e)
        {
            m.Failed(page);
            if (m == _matches) Shell.Failed(e);
            else Guard.Log("a page of an older search", e);
        }
    }

    /// <summary>One match loaded: its row shows it, in place.</summary>
    private void ShowMatch(int i)
    {
        if (_matches is not { } m) return;
        if (m.Type == SearchType.Tracks) MatchRows[i].Become(Row(m, i));
        // Another kind of card (a person's) is another tile.
        else if (Card(m, i) is var card && !MatchCards[i].Become(card)) MatchCards[i] = card;
    }

    private TrackRowViewModel Row(SearchMatches m, int i) => m[i]?.Track is { } t
        ? new(t, i, TrackLine(t), Shell.AlbumArt(t.Album.Id), () =>
        {
            Remember(RecentSearches.Track(t));
            PlayFrom(m, i);
        })
        : new(TracksPageViewModel.Unloaded, i, "", null, () => PlayFrom(m, i));

    private CardViewModel Card(SearchMatches m, int i) => m[i] switch
    {
        { Album: { } a } => AlbumCard(a),
        { Artist: { } a } => ArtistCard(a),
        _ => new CardViewModel("", "", null, null, () => { }) { IsPerson = m.Type == SearchType.Artists },
    };

    private static string TrackLine(SimpleTrackDto t) => $"{t.ArtistLine()} · {t.Album.Name}";

    private CardViewModel AlbumCard(SimpleAlbumDto album)
    {
        var card = Shell.AlbumCard(album);
        // An album known only from its downloaded tracks has no artwork links.
        if (album.Artworks is null) card = new CardViewModel(card.Title, card.Subtitle, Shell.AlbumArt(album.Id, "Medium"), null, () => Shell.OpenAlbum(album.Id)) { Target = card.Target, Year = card.Year };
        card.Opened = () => Remember(RecentSearches.Album(album));
        return card;
    }

    private CardViewModel ArtistCard(SimpleArtistDto artist) => new(artist.Name, "Artist", null, null, () =>
    {
        Remember(RecentSearches.Artist(artist.Id, artist.Name));
        Shell.OpenArtist(artist.Id, artist.Name);
    })
    {
        IsPerson = true,
        Target = new ArtistTarget(artist.Id, artist.Name),
    };

    /// <summary>Shows the list's rows, in place where they were.</summary>
    private void ShowRows()
    {
        var m = _matches;
        var rows = Enumerable.Range(0, m?.Count ?? 0);
        MatchRows.ShowInstead(m is { Type: SearchType.Tracks } ? rows.Select(i => Row(m, i)).ToList() : []);
        MatchCards.ShowInstead(m is { Type: not SearchType.Tracks } ? rows.Select(i => Card(m, i)).ToList() : []);
        PlayerChanged();
        RowsReplaced?.Invoke();
    }

    /// <summary>
    /// The row's track, up to 100 matches before it for Previous and 500 from it on. It starts at once with the loaded
    /// matches around it, and the server's answers fill the queue.
    /// </summary>
    private void PlayFrom(SearchMatches m, int index)
    {
        var from = Math.Max(0, index - ShellViewModel.QueueBefore);
        var to = Math.Min(m.Count, index + ShellViewModel.QueueMax);
        Play(m.Query, m.Loaded(index, from, to), from, to, index);
    }

    private void Play(string query, SearchRun? here, int from, int to, int index)
    {
        var context = new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, query);
        // Another device takes its queue in one command, and an unloaded row has nothing to start with: the whole answer first.
        if (here is null || (Shell.Player.Remote is not null || !Shell.Player.CanPlayHere) && here.Tracks.Count < to - from)
            Shell.PlayFromServer(() => TracksFrom(query, from, to), index - from, context, shuffleOff: false).Forget();
        else if (here.Tracks.Count == to - from)
            Shell.Play(here.Tracks, index - from, context);
        else
            Shell.PlayThenFill(here.Tracks, index - here.First, context, async () =>
            {
                var before = TracksFrom(query, from, here.First);
                var after = TracksFrom(query, here.First + here.Tracks.Count, to);
                return new QueueRest(await before, await after);
            }).Forget();
    }

    /// <summary>The server's tracks from one place to another (not included), 200 an answer.</summary>
    private async Task<IReadOnlyList<SimpleTrackDto>> TracksFrom(string query, int from, int to)
    {
        var pages = Enumerable.Range(0, (to - from + SearchMatches.PageSize - 1) / SearchMatches.PageSize)
            .Select(p => from + p * SearchMatches.PageSize)
            .Select(at => Api.SearchPage(query, SearchType.Tracks, at, Math.Min(SearchMatches.PageSize, to - at)));
        return (await Task.WhenAll(pages)).SelectMany(r => r.Tracks).Select(t => t.Simple()).ToList();
    }

    /// <summary>A track under All: on through all the matches, or the shown list when it is on this computer.</summary>
    private void PlayFromOverview(string query, int index)
    {
        var total = DownloadedOnly || Shell.Offline ? _tracks.Count : Math.Max(_totals.Tracks, _tracks.Count);
        var from = Math.Max(0, index - ShellViewModel.QueueBefore);
        var to = Math.Min(total, index + ShellViewModel.QueueMax);
        Play(query, new SearchRun(from, _tracks[from..Math.Min(to, _tracks.Count)]), from, to, index);
    }

    /// <summary>The server went away: the list keeps the rows that have loaded. It is back: the whole list again.</summary>
    private void OfflineChanged()
    {
        OnPropertyChanged(nameof(ShowSaved));
        if (_matches is not { } m) return;
        if (Shell.Offline && !m.Local)
        {
            _matches = m.OnlyLoaded();
            ShowRows();
            Visibility();
        }
        else if (!Shell.Offline && !DownloadedOnly && m.Local) Run().Forget();
    }

    public string TopTitle => Top?.Artist?.Name ?? Top?.Album?.Name ?? Top?.Track?.Title ?? "";
    public string TopKind => Top?.Kind switch { SearchResultKind.Artist => "Artist", SearchResultKind.Album => "Album", _ => "Track" };
    public bool TopIsArtist => Top?.Kind == SearchResultKind.Artist;
    /// <summary>"Top result: title, kind", as iOS reads it.</summary>
    public string TopName => $"Top result: {TopTitle}, {TopKind}";
    public Uri? TopCover => Top?.Album is { } a ? Shell.Art(a.Artworks) : Top?.Track is { } t ? Shell.AlbumArt(t.Album.Id, "Medium") : null;

    partial void OnQueryChanged(string value)
    {
        // Recent searches give way as soon as there is text, before the results come.
        OnPropertyChanged(nameof(ShowPills));
        OnPropertyChanged(nameof(ShowRecent));
        OnPropertyChanged(nameof(ShowNoRecent));
        ToTop?.Invoke();
        Run().Forget();
    }
    partial void OnFilterChanged(SearchFilter value)
    {
        // The other filter's list is another list.
        _matches = null;
        ShowRows();
        Visibility();
        ToTop?.Invoke();
        // All's answer is kept while the text is the same.
        if (value == SearchFilter.All && _overviewOf == Query.Trim())
        {
            // The filter's first page can still be on its way: its rows have no place under All.
            _cts?.Cancel();
            ShowEmpty();
        }
        else Run(typing: false).Forget();
    }
    partial void OnTopChanged(SearchTopResult? value)
    {
        OnPropertyChanged(nameof(ShowTop));
        OnPropertyChanged(nameof(ShowTopRow));
        OnPropertyChanged(nameof(TopTitle));
        OnPropertyChanged(nameof(TopKind));
        OnPropertyChanged(nameof(TopIsArtist));
        OnPropertyChanged(nameof(TopName));
        OnPropertyChanged(nameof(TopCover));
    }

    [RelayCommand] private void SetFilter(SearchFilter f) => Filter = f;

    [RelayCommand]
    private void ClearRecent()
    {
        Shell.RecentSearches.Clear();
        RefreshRecent();
    }

    /// <summary>Opened or played from search: added to Recent searches, or moved to the top.</summary>
    private void Remember(RecentSearch item)
    {
        Shell.RecentSearches.Add(item);
        RefreshRecent();
    }

    /// <summary>The rows from the saved list (also when the page shows again, since another Search page may have changed it).</summary>
    public void RefreshRecent()
    {
        Recent.Clear();
        foreach (var item in Shell.RecentSearches.Items) Recent.Add(RecentRow(item));
        Visibility();
    }

    private RecentSearchRowViewModel RecentRow(RecentSearch item)
    {
        MenuTarget? target = item.Kind switch
        {
            RecentSearchKind.Artist => new ArtistTarget(item.Id, item.Title),
            // The album as search had it, so its menu matches the album's menu elsewhere (Go to artist too).
            RecentSearchKind.Album => item.Album is { } a ? ShellViewModel.AlbumTarget(a) : new AlbumTarget(item.Id, item.Title, [], null),
            _ => item.Track is { } t ? new TrackTarget(t) : null,
        };
        var cover = item.AlbumId is { } album ? Shell.AlbumArt(album) : null;
        return new RecentSearchRowViewModel(item, cover, target, () => OpenRecent(item, target), () =>
        {
            Shell.RecentSearches.Remove(item);
            RefreshRecent();
        });
    }

    /// <summary>An artist or album opens (greyed ones too, as elsewhere); a track plays alone, unless it is greyed offline.</summary>
    private void OpenRecent(RecentSearch item, MenuTarget? target)
    {
        switch (item.Kind)
        {
            case RecentSearchKind.Artist:
                Remember(item);
                Shell.OpenArtist(item.Id, item.Title);
                break;
            case RecentSearchKind.Album:
                Remember(item);
                Shell.OpenAlbum(item.Id);
                break;
            case RecentSearchKind.Track when item.Track is { } t:
                if (target is not null && Shell.Downloads.Missing(target))
                {
                    DownloadMarks.Blocked?.Invoke(target);
                    return;
                }
                Remember(item);
                Shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, t.Title));
                break;
        }
    }

    [RelayCommand]
    private void OpenTop()
    {
        if (Top?.Artist is { } a)
        {
            Remember(RecentSearches.Artist(a.Id, a.Name));
            Shell.OpenArtist(a.Id, a.Name);
        }
        else if (Top?.Album is { } al)
        {
            Remember(RecentSearches.Album(al));
            Shell.OpenAlbum(al.Id);
        }
        else if (Top?.Track is { } full)
        {
            // A track's Top result plays it alone, as iOS does, and the page stays on Search.
            var t = full.Simple();
            var target = new TrackTarget(t);
            if (Shell.Downloads.Missing(target))
            {
                DownloadMarks.Blocked?.Invoke(target);
                return;
            }
            Remember(RecentSearches.Track(t));
            Shell.Play([t], 0, new PlaybackContext(PlaybackContextKind.Search, Guid.Empty, Query));
        }
    }

    protected override Task Load()
    {
        RefreshRecent();
        return Search();
    }

    /// <summary>Searches as the text changes. Nobody waits for it, so it shows its own errors.</summary>
    private async Task Run(bool typing = true)
    {
        try
        {
            await Search(typing);
        }
        catch (Exception e)
        {
            Guard.Log("search", e);
            Clear();
            ShowError(e);
        }
    }

    /// <summary>Throws when the search fails, so a page that is opening shows the error (EnsureLoaded).</summary>
    private async Task Search(bool typing = true)
    {
        _cts?.Cancel();
        var cts = _cts = new CancellationTokenSource();
        var q = Query.Trim();
        if (q.Length == 0)
        {
            Error = null;
            Clear();
            return;
        }
        try
        {
            if (typing) await Task.Delay(200, cts.Token);
            if (Type == SearchType.All)
            {
                var r = await Overview(q, cts.Token);
                if (cts.IsCancellationRequested) return;
                Error = null;
                Clear();
                ShowOverview(q, r);
            }
            else
            {
                var m = await Matches(q, Type, cts.Token);
                if (cts.IsCancellationRequested) return;
                Error = null;
                if (_overviewOf != q) Clear();
                _matches = m;
                ShowRows();
            }
            ShowEmpty();
        }
        catch (Exception e) when (cts.IsCancellationRequested)
        {
            // Newer text took over: this answer, or its failure, no longer matters.
            if (e is not OperationCanceledException) Guard.Log("an older search", e);
        }
    }

    /// <summary>All's answer. With Downloaded only, a server that can't be reached leaves the downloads.</summary>
    private async Task<SearchResult> Overview(string q, CancellationToken ct = default)
    {
        try
        {
            return await Api.Search(q, SearchType.All, 24, ct);
        }
        catch (CoralApiException e) when (e.Unreachable && DownloadedOnly)
        {
            Shell.Failed(e);
            return Nothing;
        }
    }

    private static readonly SearchResult Nothing = new() { Artists = [], Albums = [], Tracks = [], TotalArtists = 0, TotalAlbums = 0, TotalTracks = 0 };

    /// <summary>
    /// A filter's list. Offline it is the answer saved for this filter, else what is of its type in the one saved for All.
    /// </summary>
    private async Task<SearchMatches> Matches(string q, SearchType type, CancellationToken ct = default, SearchMatches? old = null)
    {
        SearchResult first;
        var saved = false;
        try
        {
            first = await Api.Search(q, type, SearchMatches.PageSize, ct);
        }
        catch (CoralApiException e) when (e.Unreachable)
        {
            Console.Error.WriteLine($"[Coral] search, from the saved answer: {e.Message}");
            first = await Overview(q, ct);
            saved = true;
        }
        if (DownloadedOnly) return SearchMatches.Here(q, type, Downloaded(q, type, SearchMatch.From(first, type)));
        var matches = SearchMatches.FromServer(q, type, first, old);
        return saved || Shell.Offline ? matches.OnlyLoaded() : matches;
    }

    /// <summary>
    /// Downloaded only: the server's matches that are here, then the other downloads that match on this computer.
    /// </summary>
    private IEnumerable<SearchMatch> Downloaded(string q, SearchType type, IReadOnlyList<SearchMatch> server)
    {
        var here = Shell.Downloads.Find(q);
        var more = type switch
        {
            SearchType.Tracks => here.Select(SearchMatch.Of),
            SearchType.Albums => here.GroupBy(t => t.Album.Id).Select(g => SearchMatch.Of(AlbumOf([.. g]))),
            _ => here.SelectMany(t => t.Artists).Where(a => !a.IsVariousArtists())
                .Select(a => SearchMatch.Of(new SimpleArtistDto { Id = a.Id, Name = a.Name, Favorited = a.Favorited })),
        };
        return server.Where(m => Shows(TargetOf(m))).Concat(more).DistinctBy(m => m.Id);
    }

    /// <summary>An album as its downloaded tracks know it.</summary>
    private static SimpleAlbumDto AlbumOf(IReadOnlyList<SimpleTrackDto> tracks) => new()
    {
        Id = tracks[0].Album.Id, Name = tracks[0].Album.Name, ReleaseYear = 0, CreatedAt = default, Favorited = false,
        Artists = tracks.SelectMany(t => t.Artists).Where(a => a.Role == ArtistRole.Main).DistinctBy(a => a.Id)
            .Select(a => new SimpleArtistDto { Id = a.Id, Name = a.Name, Favorited = a.Favorited }).ToList(),
    };

    private static MenuTarget TargetOf(SearchMatch m) =>
        m.Album is { } al ? ShellViewModel.AlbumTarget(al) : m.Artist is { } a ? new ArtistTarget(a.Id, a.Name) : new TrackTarget(m.Track!);

    private void ShowOverview(string q, SearchResult r)
    {
        IReadOnlyList<SearchMatch> Of(SearchType type) =>
            DownloadedOnly ? Downloaded(q, type, SearchMatch.From(r, type)).ToList() : SearchMatch.From(r, type);
        var tracks = Of(SearchType.Tracks);
        var albums = Of(SearchType.Albums);
        var artists = Of(SearchType.Artists);
        _totals = DownloadedOnly
            ? new(tracks.Count, albums.Count, artists.Count)
            : new(SearchMatch.Total(r, SearchType.Tracks), SearchMatch.Total(r, SearchType.Albums), SearchMatch.Total(r, SearchType.Artists));
        Top = r.TopResult is { } top && Shows(TopTarget(top)) ? top : null;
        _tracks = tracks.Select(m => m.Track!).ToList();
        for (var i = 0; i < _tracks.Count; i++)
        {
            var index = i;
            var t = _tracks[i];
            Tracks.Add(new TrackRowViewModel(t, i, TrackLine(t), Shell.AlbumArt(t.Album.Id), () =>
            {
                Remember(RecentSearches.Track(t));
                PlayFromOverview(q, index);
            }));
        }
        foreach (var m in albums) Albums.Add(AlbumCard(m.Album!));
        foreach (var m in artists) Artists.Add(ArtistCard(m.Artist!));
        PlayerChanged();
        _shown = r;
        _overviewOf = q;
    }

    /// <summary>What the page says when what it shows is empty.</summary>
    private void ShowEmpty()
    {
        var none = All ? Top is null && Tracks.Count == 0 && Albums.Count == 0 && Artists.Count == 0 : _matches is { Count: 0 };
        var q = Query.Trim();
        // Downloaded only: say so, with the way out, instead of "No results".
        FilteredOut = none && DownloadedOnly
            ? new FilterEmpty($"Nothing downloaded matches “{q}”", "Show everything")
            : null;
        NoResults = none && FilteredOut is null ? $"No results for “{q}”" : null;
        Visibility();
    }

    /// <summary>All's answer on screen, and the text it is for.</summary>
    private SearchResult? _shown;
    private string? _overviewOf;

    private void Forget() => _overviewOf = null;

    public override bool ShowsLibrary => true;

    /// <summary>
    /// The library changed. All asks again, and touches the page only when the answer changed. A filter's list loads
    /// again in place: its first page and total, then the pages on screen, and the others when they show.
    /// </summary>
    protected override async Task LoadAgain()
    {
        var q = Query.Trim();
        if (q.Length == 0) return;
        if (_matches is { } old)
        {
            Forget();
            var m = await Matches(q, old.Type, old: old);
            if (_matches != old || q != Query.Trim()) return;
            _matches = m;
            ShowRows();
            ShowEmpty();
            return;
        }
        var r = await Overview(q);
        if (q != Query.Trim() || !All || Json(r) == Json(_shown)) return;
        await Run();
    }

    private static string Json(SearchResult? r) => System.Text.Json.JsonSerializer.Serialize(r, CoralApi.Json);

    private static MenuTarget? TopTarget(SearchTopResult top) =>
        top.Artist is { } a ? new ArtistTarget(a.Id, a.Name)
        : top.Album is { } al ? ShellViewModel.AlbumTarget(al)
        : top.Track is { } t ? new TrackTarget(t.Simple())
        : null;

    /// <summary>"No results for “term”", centred 120px down, with a hint.</summary>
    [ObservableProperty] private string? _noResults;

    private void Clear()
    {
        NoResults = null;
        FilteredOut = null;
        Top = null;
        Tracks.Clear();
        Albums.Clear();
        Artists.Clear();
        _tracks = [];
        _totals = new(0, 0, 0);
        _shown = null;
        _overviewOf = null;
        _matches = null;
        ShowRows();
        Visibility();
    }

    private void Visibility()
    {
        OnPropertyChanged(nameof(ShowPills));
        OnPropertyChanged(nameof(ShowRecent));
        OnPropertyChanged(nameof(ShowNoRecent));
        OnPropertyChanged(nameof(ShowTop));
        OnPropertyChanged(nameof(ShowTracks));
        OnPropertyChanged(nameof(ShowTopRow));
        OnPropertyChanged(nameof(ShowAlbums));
        OnPropertyChanged(nameof(ShowArtists));
        OnPropertyChanged(nameof(ShownTracks));
        OnPropertyChanged(nameof(ShownAlbums));
        OnPropertyChanged(nameof(MoreTracks));
        OnPropertyChanged(nameof(MoreAlbums));
        OnPropertyChanged(nameof(ShownArtists));
        OnPropertyChanged(nameof(MoreArtists));
        OnPropertyChanged(nameof(CountLine));
        OnPropertyChanged(nameof(ShowSaved));
    }

    public override void PlayerChanged()
    {
        var current = Shell.Player.Current?.Track.Id;
        foreach (var row in Tracks.Concat(MatchRows)) row.IsPlaying = row.Track.Id == current;
    }
}

// MARK: Queue

/// <summary>Queue: 2×2 mosaic header, Pause / Shuffle / Clear, the whole user queue with drag handles.</summary>
public sealed partial class QueuePageViewModel(ShellViewModel shell) : PageViewModel(shell)
{
    public override double WashHeight => 600;
    public override string Heading => "Queue";
    public ObservableCollection<TrackRowViewModel> Rows { get; } = [];
    public IReadOnlyList<Uri> Mosaic { get; private set; } = [];
    public string Details { get; private set; } = "";
    public bool ShowsPause => !Shell.Player.Paused && Shell.Player.Current is not null;
    public bool NoUpNext { get; private set; }
    public string UpNextEmpty => Shell.NowPlaying.UpNextEmpty;

    protected override Task Load()
    {
        Shell.Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Player.Paused)) OnPropertyChanged(nameof(ShowsPause));
            if (e.PropertyName is nameof(Player.Autoplay) or nameof(Player.Repeat)) OnPropertyChanged(nameof(UpNextEmpty));
        };
        PlayerChanged();
        return Task.CompletedTask;
    }

    public override void PlayerChanged()
    {
        Rows.Clear();
        var queue = Shell.Player.Queue;
        var mine = Enumerable.Range(0, queue.Count).Where(i => !queue[i].Auto).ToList();
        for (var n = 0; n < mine.Count; n++)
        {
            var qi = mine[n];
            var item = queue[qi];
            Rows.Add(new TrackRowViewModel(item.Track, n, item.Track.ArtistLine(), Shell.AlbumArt(item.Track.Album.Id), () => Shell.Player.Jump(qi))
            {
                QueueId = item.Id,
                IsPlaying = qi == Shell.Player.Index,
            });
        }
        Mosaic = mine.Select(i => queue[i].Track.Album.Id).Distinct().Take(4).Select(id => Shell.AlbumArt(id, "Medium")).OfType<Uri>().ToList();
        Details = $"{ModelExtensions.Count(mine.Count, "track")} · {ModelExtensions.Length(mine.Sum(i => queue[i].Track.DurationInSeconds))}";
        // After Clear (or at the end), nothing follows the playing track.
        NoUpNext = Shell.Player.Index is { } at && !mine.Any(i => i > at);
        OnPropertyChanged(nameof(NoUpNext));
        OnPropertyChanged(nameof(UpNextEmpty));
        OnPropertyChanged(nameof(Mosaic));
        OnPropertyChanged(nameof(Details));
        OnPropertyChanged(nameof(ShowsPause));
    }

    [RelayCommand]
    private void PlayOrPause()
    {
        if (Shell.Player.Current is not null) Shell.Player.Toggle();
    }

    [RelayCommand]
    private void ShuffleQueue()
    {
        var items = Shell.Player.Queue.Where(q => !q.Auto).Select(q => q with { }).ToList();
        if (items.Count > 0) Shell.Player.ShufflePlay(items, Shell.Player.Context);
    }

    [RelayCommand] private void Clear() => Shell.Player.ClearQueue();

    public void Move(int from, int to) => Shell.Player.Move(from, to);
}
