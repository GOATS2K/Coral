using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// One type of release on the artist page ("Albums", "EPs"…): its heading (no heading when a type is picked), See all
/// when All shows only its first two rows, then its rows: card rows, and the open release's tracklist under its row.
/// </summary>
public sealed record ArtistReleaseSection(string Title, bool ShowTitle, bool HasSeeAll, IReadOnlyList<object> Rows, Action seeAll)
{
    public IRelayCommand SeeAllCommand { get; } = new RelayCommand(seeAll);
}

/// <summary>
/// A release's tracklist on the artist page: title, details, Play, Shuffle, Go to album and its tracks.
/// Design review: <see cref="Side"/> false is option A (a panel under the card's row, with a notch under the card);
/// true is option B (a column beside the cards).
/// </summary>
public sealed partial class ReleaseTracksViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly SimpleAlbumDto _release;
    private readonly Action _close;
    private List<SimpleTrackDto> _tracks = [];

    public ReleaseTracksViewModel(ShellViewModel shell, SimpleAlbumDto release, bool side, Action close)
    {
        _shell = shell;
        _release = release;
        _close = close;
        Side = side;
        Cover = shell.Art(release.Artworks);
    }

    public Guid Id => _release.Id;
    public string Title => _release.Name;
    public Uri? Cover { get; }
    public bool Side { get; }
    public bool Below => !Side;
    [ObservableProperty] private string _details = "";
    /// <summary>Option A: one cell per grid column, true under the open card, for the notch.</summary>
    public IReadOnlyList<NotchCell> Notch { get; init; } = [];
    public int Columns { get; init; } = 6;
    /// <summary>Option A: two columns of tracks, the first half on the left. Option B: all in <see cref="Left"/>.</summary>
    [ObservableProperty] private IReadOnlyList<TrackRowViewModel> _left = [];
    [ObservableProperty] private IReadOnlyList<TrackRowViewModel> _right = [];

    private PlaybackContext Ctx => new(PlaybackContextKind.Album, _release.Id, _release.Name);

    public async Task Load()
    {
        var album = await _shell.Api!.Album(_release.Id);
        _tracks = album.Tracks.AlbumOrder().ToList();
        static int Disc(SimpleTrackDto t) => Math.Max(t.DiscNumber, 1);
        var discs = _tracks.Select(Disc).Distinct().Count() > 1;
        var compilation = album.IsCompilation();
        List<TrackRowViewModel> rows = [];
        for (var i = 0; i < _tracks.Count; i++)
        {
            var index = i;
            var newDisc = discs && (i == 0 || Disc(_tracks[i]) != Disc(_tracks[i - 1]));
            rows.Add(new TrackRowViewModel(_tracks[i], i, compilation ? _tracks[i].ArtistLine() : null, null, () => _shell.Play(_tracks, index, Ctx))
            {
                Number = _tracks[i].TrackNumber > 0 ? _tracks[i].TrackNumber.ToString() : "",
                DiscHeader = newDisc ? $"Disc {Disc(_tracks[i])}" : null,
            });
        }
        var half = Side ? rows.Count : (rows.Count + 1) / 2;
        Left = rows.Take(half).ToList();
        Right = rows.Skip(half).ToList();
        var length = _tracks.Sum(t => t.DurationInSeconds);
        Details = string.Join(" · ", new[] { Side ? _release.ArtistAndYear() : _release.TypeAndYear(), _tracks.Count == 1 ? "1 track" : $"{_tracks.Count} tracks", ModelExtensions.Length(length) }
            .Where(s => s.Length > 0));
    }

    [RelayCommand]
    private void Play()
    {
        _shell.Player.Shuffle = false;
        _shell.Play(_tracks, 0, Ctx);
    }

    [RelayCommand]
    private void ShufflePlay() => _shell.Player.ShufflePlay(_tracks.Select(t => new QueueItem(t, null)).ToList(), Ctx);

    [RelayCommand]
    private void GoToAlbum() => _shell.OpenAlbum(_release.Id);

    [RelayCommand]
    private void Close() => _close();
}

/// <summary>Option A: one grid column above the tracklist; the open card's column draws the notch.</summary>
public sealed record NotchCell(bool Show);
