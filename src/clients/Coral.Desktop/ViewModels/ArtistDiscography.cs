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
/// A release and its tracks on the artist page. <see cref="Side"/> false: a block in the list view, every release open,
/// its head with the cover, title, line and a Play circle. True: the grid view's column beside the covers, with Play,
/// Shuffle, Go to album and ×.
/// </summary>
public sealed partial class ReleaseTracksViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly SimpleAlbumDto _release;
    private readonly Action _close;
    private readonly string? _by;
    private List<SimpleTrackDto> _tracks = [];
    private Task? _load;

    /// <param name="by">The line's first part for other artists' releases; own releases start with the year.</param>
    public ReleaseTracksViewModel(ShellViewModel shell, SimpleAlbumDto release, bool side, Action close, string? by = null)
    {
        _shell = shell;
        _release = release;
        _close = close;
        _by = side ? by ?? release.ArtistLine() : by;
        Side = side;
        Cover = shell.Art(release.Artworks);
        Details = Line(null);
    }

    public Guid Id => _release.Id;
    public string Title => _release.Name;
    public Uri? Cover { get; }
    public bool Side { get; }
    public bool Block => !Side;
    [ObservableProperty] private string _details;
    [ObservableProperty] private IReadOnlyList<TrackRowViewModel> _rows = [];

    private PlaybackContext Ctx => new(PlaybackContextKind.Album, _release.Id, _release.Name);

    private string Line(int? length) => string.Join(" · ", new[]
    {
        _by ?? "", _release.ReleaseYear > 0 ? $"{_release.ReleaseYear}" : "",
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
    private void ShufflePlay() => _shell.Player.ShufflePlay(_tracks.Select(t => new QueueItem(t, null)).ToList(), Ctx);

    [RelayCommand]
    private void GoToAlbum() => _shell.OpenAlbum(_release.Id);

    [RelayCommand]
    private void Close() => _close();
}
