using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.ViewModels;

/// <summary>One row of covers in the artist page's grid (covers 180 wide at least, as on the web).</summary>
public sealed record ArtistCardRow(IReadOnlyList<CardViewModel> Cards);

/// <summary>
/// One type of release on the artist page ("Albums", "EPs"…): its heading (none when a type is picked), See all when
/// the grid shows only its first two rows, then its rows: release blocks (list) or card rows (grid).
/// </summary>
public sealed record ArtistReleaseSection(string Title, bool ShowTitle, bool HasSeeAll, IReadOnlyList<object> Rows, Action seeAll)
{
    public IRelayCommand SeeAllCommand { get; } = new RelayCommand(seeAll);
}

/// <summary>
/// A release and its tracks in the artist page's list view, every release open: one line with the 128px cover, the
/// title, the line and the icons (Play, Shuffle, heart, ···), then the tracks.
/// </summary>
public sealed partial class ReleaseTracksViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly SimpleAlbumDto _release;
    private readonly Guid _artistId;
    private readonly string? _by;
    private readonly Func<Guid, Task<AlbumDto>> _album;
    private List<SimpleTrackDto> _tracks = [];
    private Task? _load;

    /// <param name="artistId">The page's artist: other artists are named, the page's artist is not.</param>
    /// <param name="by">The line's first part for other artists' releases ("Riya", "Compilation"); own releases start
    /// with the year, or "with" and the other artists.</param>
    /// <param name="album">Loads the release with its tracks (the artist page loads 20 releases at a time).</param>
    public ReleaseTracksViewModel(ShellViewModel shell, SimpleAlbumDto release, Guid artistId, string? by = null, Func<Guid, Task<AlbumDto>>? album = null)
    {
        _shell = shell;
        _album = album ?? (id => shell.Api!.Album(id));
        _release = release;
        _artistId = artistId;
        _by = by;
        Cover = shell.Art(release.Artworks);
        Favorited = shell.IsFavourite(release.Id, release.Favorited);
        // The names in the line, each a link: other artists of an own release ("with SpectraSoul"), or the artists of
        // someone else's release. A compilation says "Compilation".
        var named = by is null ? release.Artists.Where(a => a.Id != artistId).ToList()
            : release.IsCompilation() ? [] : release.Artists.Where(a => a.Id != artistId).ToList();
        Links = named.Select((a, i) => new ArtistLink(a.Name, i == 0 ? "" : i == named.Count - 1 ? " & " : ", ", () => shell.OpenArtist(a.Id, a.Name))).ToList();
        LinesBefore = by is null && named.Count > 0 ? "with " : "";
        Details = Line(null);
    }

    public Guid Id => _release.Id;
    public string Title => _release.Name;
    public Uri? Cover { get; }
    /// <summary>The artists named in the line, each a link, after <see cref="LinesBefore"/> ("with ").</summary>
    public IReadOnlyList<ArtistLink> Links { get; }
    public bool HasLinks => Links.Count > 0;
    public string LinesBefore { get; }
    public bool HasLinesBefore => LinesBefore.Length > 0;
    /// <summary>The line after the names: "2015 · 26 tracks · 2 h 12 min", or "Compilation · 2019 · …".</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(LineRest))] private string _details;
    /// <summary>What follows the names in the line: " · 2015 · 26 tracks · 2 h 12 min", or the whole line without names.</summary>
    public string LineRest => HasLinks && Details.Length > 0 ? $" · {Details}" : Details;
    [ObservableProperty] private bool _favorited;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(PendingHeight))] private IReadOnlyList<TrackRowViewModel> _rows = [];
    /// <summary>Before the tracks load: the height of their rows and disc headings, so the page keeps its length.</summary>
    public double PendingHeight => Rows.Count > 0 ? 0 : TracksHeight(_release.TrackCount ?? 0, _release.DiscCount ?? 1);
    /// <summary>Why the tracks didn't load, with Try again; null while they load or once they are there.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(HasFailed))] private string? _failed;
    public bool HasFailed => Failed is not null;

    /// <summary>52 a track; a disc heading 32, 8 above the first and 24 above the next (TrackNumberRow.DiscHeaderMargin).</summary>
    public static double TracksHeight(int tracks, int discs) => 52 * tracks + (discs > 1 ? 32 * discs + 8 + 24 * (discs - 1) : 0);

    /// <summary>
    /// The release's height before it is drawn: the line (the 128 cover, 16 and the hairline), 16, then the tracks. A
    /// title on two lines makes the drawn one taller; the list then keeps the drawn height (<see cref="Drawn"/>).
    /// </summary>
    public double Estimated => 128 + 16 + 1 + 16 + TracksHeight(_release.TrackCount ?? 0, _release.DiscCount ?? 1);
    /// <summary>The height it had when it was last drawn, and the width it was drawn at.</summary>
    public DrawnSize? Drawn { get; set; }
    /// <summary>For the ··· menu (the album's menu).</summary>
    public AlbumTarget Target => new(_release.Id, _release.Name, _release.Artists, _release.Artworks, Favorited, _release.Type);

    private PlaybackContext Ctx => new(PlaybackContextKind.Album, _release.Id, _release.Name);

    /// <summary>Playback started from this release (its Play, a track row, the small bar).</summary>
    private bool IsContext => _shell.Player.Context is { Kind: PlaybackContextKind.Album } c && c.Id == _release.Id;
    /// <summary>The release plays: its circle and the small bar's show Pause.</summary>
    public bool ShowsPause => IsContext && !_shell.Player.Paused;
    /// <summary>"Play Elements" or "Pause Elements", the circle's name.</summary>
    public string PlayName => $"{(ShowsPause ? "Pause" : "Play")} {Title}";
    public string PlayTip => ShowsPause ? "Pause" : "Play";

    /// <summary>The player changed (the track, Pause, where playback started).</summary>
    public void PlayerChanged()
    {
        OnPropertyChanged(nameof(ShowsPause));
        OnPropertyChanged(nameof(PlayName));
        OnPropertyChanged(nameof(PlayTip));
    }

    private string Line(int? length) => string.Join(" · ", new[]
    {
        HasLinks ? "" : _by ?? "", _release.ReleaseYear > 0 ? $"{_release.ReleaseYear}" : "",
        length is null ? "" : _tracks.Count == 1 ? "1 track" : $"{_tracks.Count} tracks",
        length is { } l ? ModelExtensions.Length(l) : "",
    }.Where(x => x.Length > 0));

    /// <summary>Loads the tracks once (the list loads a block well before it comes on screen). A failed load says so,
    /// and the next call (Try again, Play) asks again.</summary>
    public Task Load()
    {
        if (_load is { IsFaulted: true }) _load = null;
        return _load ??= LoadNow();
    }

    [RelayCommand]
    private Task TryAgain() => Loaded();

    /// <summary>The tracks, loaded now if they aren't there (Play, Shuffle, Try again). False when they didn't load:
    /// the release says so.</summary>
    private async Task<bool> Loaded()
    {
        try
        {
            await Load();
            return true;
        }
        catch (CoralApiException)
        {
            return false;
        }
    }

    private async Task LoadNow()
    {
        AlbumDto album;
        try
        {
            Failed = null;
            album = await _album(_release.Id);
        }
        catch (CoralApiException e)
        {
            Failed = e.Message;
            throw;
        }
        _tracks = album.Tracks.AlbumOrder().ToList();
        static int Disc(SimpleTrackDto t) => Math.Max(t.DiscNumber, 1);
        var discs = _tracks.Select(Disc).Distinct().Count() > 1;
        var compilation = album.IsCompilation();
        // Whose tracks need no names: the page's artist alone, or for someone else's release its own artists (the line
        // names them).
        var implied = _by is null ? [_artistId] : album.Artists.Select(a => a.Id).ToList();
        List<TrackRowViewModel> rows = [];
        for (var i = 0; i < _tracks.Count; i++)
        {
            var index = i;
            var track = _tracks[i];
            var newDisc = discs && (i == 0 || Disc(track) != Disc(_tracks[i - 1]));
            var main = track.Artists.Where(a => a.Role == ArtistRole.Main).ToList();
            var same = main.Count == implied.Count && main.All(a => implied.Contains(a.Id));
            var named = compilation || !same ? (main.Count > 0 ? main : track.Artists.ToList()) : [];
            rows.Add(new TrackRowViewModel(track, i, null, null, () => _ = _shell.PlayFromServer(Tracks, index, Ctx, shuffleOff: false))
            {
                Number = track.TrackNumber > 0 ? track.TrackNumber.ToString() : "",
                DiscHeader = newDisc ? $"Disc {Disc(track)}" : null,
                SubtitleLinks = named.Select((a, n) => new ArtistLink(a.Name, n == 0 ? "" : ", ", () => _shell.OpenArtist(a.Id, a.Name))).ToList(),
            });
        }
        Rows = rows;
        Details = Line(_tracks.Sum(t => t.DurationInSeconds));
    }

    /// <summary>Plays the release from its first track; while it plays, pauses it, and then goes on.</summary>
    [RelayCommand]
    private async Task Play()
    {
        if (IsContext)
        {
            _shell.Player.Toggle();
            return;
        }
        await _shell.PlayFromServer(Tracks, 0, Ctx, shuffleOff: true);
    }

    /// <summary>The tracks, loaded first when they aren't there: a failure shows on the release and as a toast.</summary>
    private async Task<IReadOnlyList<SimpleTrackDto>> Tracks()
    {
        await Load();
        return _tracks;
    }

    [RelayCommand]
    private Task ShufflePlay() => _shell.PlayFromServer(Tracks, 0, Ctx, shuffleOff: false, shuffle: true);

    [RelayCommand]
    private async Task ToggleFavorite()
    {
        var want = !Favorited;
        Favorited = want;
        _shell.NoteFavourite(_release.Id, want);
        try { await _shell.Api!.SetFavoriteAlbum(_release.Id, want); }
        catch (CoralApiException e) { Favorited = !want; _shell.NoteFavourite(_release.Id, !want); _shell.Failed(e); }
    }

    [RelayCommand]
    private void GoToAlbum() => _shell.OpenAlbum(_release.Id);
}

/// <summary>A release's height on screen, at the list's width.</summary>
public sealed record DrawnSize(double Height, double Width);

/// <summary>An artist's releases of one kind ("EPs", "Featured in"...).</summary>
public sealed record ReleaseGroup(string Title, IReadOnlyList<SimpleAlbumDto> Albums);

/// <summary>A discography filter pill: All, or one type of release.</summary>
public sealed partial class DiscographyFilter(string title, Action<DiscographyFilter> pick) : ObservableObject
{
    public string Title { get; } = title;
    [ObservableProperty] private bool _isSelected;

    [RelayCommand]
    private void Pick() => pick(this);
}

/// <summary>The artist page's types of release and their orders.</summary>
internal static class Discography
{
    private static int Kind(SimpleAlbumDto a) => a.Type switch { AlbumType.EP or AlbumType.MiniAlbum => 1, AlbumType.Single => 2, _ => 0 };

    /// <summary>Newest first (year, then the full date), then albums, EPs, singles, then title (iOS ReleaseGroup.newest).</summary>
    internal static IEnumerable<SimpleAlbumDto> Newest(IEnumerable<SimpleAlbumDto> r) =>
        r.NewestFirst().ThenBy(Kind).ThenBy(a => a.Name, Grid.Text);

    /// <summary>The sort menu's order: Newest, Oldest or Title.</summary>
    internal static IEnumerable<SimpleAlbumDto> Ordered(IEnumerable<SimpleAlbumDto> r, string sort) => sort switch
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
}
