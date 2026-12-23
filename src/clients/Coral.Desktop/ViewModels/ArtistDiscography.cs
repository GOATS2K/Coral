using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// One type of release on the artist page ("Albums", "EPs"…): its heading (none when a type is picked), See all when
/// the grid shows only its first two rows, then its rows: release blocks (list) or card rows (grid).
/// </summary>
public sealed record ArtistReleaseSection(string Title, bool ShowTitle, bool HasSeeAll, IReadOnlyList<object> Rows, Action seeAll)
{
    public IRelayCommand SeeAllCommand { get; } = new RelayCommand(seeAll);
}

/// <summary>
/// A release and its tracks on the artist page. <see cref="Side"/> false: a block in the list view, every release open:
/// one line with the 128px cover, the title, the line and the icons (Play, Shuffle, heart, ···), then the tracks. True:
/// the grid view's column beside the covers, with Play, Shuffle, Go to album and ×.
/// </summary>
public sealed partial class ReleaseTracksViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly SimpleAlbumDto _release;
    private readonly Guid _artistId;
    private readonly Action _close;
    private readonly string? _by;
    private List<SimpleTrackDto> _tracks = [];
    private Task? _load;

    /// <param name="artistId">The page's artist: other artists are named, the page's artist is not.</param>
    /// <param name="by">The line's first part for other artists' releases ("Riya", "Compilation"); own releases start
    /// with the year, or "with" and the other artists.</param>
    public ReleaseTracksViewModel(ShellViewModel shell, SimpleAlbumDto release, Guid artistId, bool side, Action close, string? by = null)
    {
        _shell = shell;
        _release = release;
        _artistId = artistId;
        _close = close;
        _by = by;
        Side = side;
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
    public bool Side { get; }
    public bool Block => !Side;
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
    [ObservableProperty] private IReadOnlyList<TrackRowViewModel> _rows = [];
    /// <summary>For the ··· menu (the album's menu).</summary>
    public AlbumTarget Target => new(_release.Id, _release.Name, _release.Artists, _release.Artworks, Favorited, _release.Type);

    private PlaybackContext Ctx => new(PlaybackContextKind.Album, _release.Id, _release.Name);

    private string Line(int? length) => string.Join(" · ", new[]
    {
        HasLinks ? "" : _by ?? "", _release.ReleaseYear > 0 ? $"{_release.ReleaseYear}" : "",
        length is null ? "" : _tracks.Count == 1 ? "1 track" : $"{_tracks.Count} tracks",
        length is { } l ? ModelExtensions.Length(l) : "",
    }.Where(x => x.Length > 0));

    /// <summary>Loads the tracks once (the list loads a block when it comes near the window).</summary>
    public Task Load() => _load ??= LoadNow();

    private async Task LoadNow()
    {
        var album = await _shell.Api!.Album(_release.Id);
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
            rows.Add(new TrackRowViewModel(track, i, null, null, () => _shell.Play(_tracks, index, Ctx))
            {
                Number = track.TrackNumber > 0 ? track.TrackNumber.ToString() : "",
                DiscHeader = newDisc ? $"Disc {Disc(track)}" : null,
                SubtitleLinks = named.Select((a, n) => new ArtistLink(a.Name, n == 0 ? "" : ", ", () => _shell.OpenArtist(a.Id, a.Name))).ToList(),
            });
        }
        Rows = rows;
        Details = Line(_tracks.Sum(t => t.DurationInSeconds));
    }

    [RelayCommand]
    private async Task Play()
    {
        await Load();
        _shell.Player.Shuffle = false;
        _shell.Play(_tracks, 0, Ctx);
    }

    [RelayCommand]
    private async Task ShufflePlay()
    {
        await Load();
        _shell.Player.ShufflePlay(_tracks.Select(t => new QueueItem(t, null)).ToList(), Ctx);
    }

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

    [RelayCommand]
    private void Close() => _close();
}
