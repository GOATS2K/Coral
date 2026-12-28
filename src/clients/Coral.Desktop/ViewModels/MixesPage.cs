using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;

namespace Coral.Desktop.ViewModels;

/// <summary>Mixes as rows, on the Mixes page and an artist's: after the artist, what is known of the tracklist.</summary>
public sealed class MixRows(ShellViewModel shell)
{
    public ObservableCollection<TrackRowViewModel> Rows { get; } = [];

    public void Show(IEnumerable<TrackDto> mixes)
    {
        Rows.ShowInstead(mixes.Select((m, i) =>
        {
            var t = m.Simple();
            return new TrackRowViewModel(t, i, t.ArtistLine(), shell.AlbumArt(t.Album.Id), () => shell.Play([t], 0, null)) { MixLink = shell.MixLink(t) };
        }).ToList());
        PlayerChanged();
    }

    /// <summary>A tracklist was made or changed, or its search moved on.</summary>
    public void Relink()
    {
        foreach (var row in Rows) row.MixLink = shell.MixLink(row.Track);
    }

    public void PlayerChanged()
    {
        var current = shell.Player.Current?.Track.Id;
        foreach (var row in Rows) row.IsPlaying = row.Track.Id == current;
    }

    /// <summary>The order of the Mixes page ("Recently added"…) or of a discography ("Newest"…).</summary>
    public static IEnumerable<TrackDto> Ordered(IReadOnlyList<TrackDto> mixes, string sort)
    {
        IEnumerable<TrackDto> ByRelease(Func<IEnumerable<SimpleAlbumDto>, IEnumerable<SimpleAlbumDto>> order) =>
            order(mixes.Select(m => m.Album).DistinctBy(a => a.Id)).SelectMany(a => mixes.Where(m => m.Album.Id == a.Id));
        return sort switch
        {
            "Newest" => ByRelease(a => a.NewestFirst()),
            "Oldest" => ByRelease(a => a.OldestFirst()),
            "Longest" => mixes.OrderByDescending(m => m.DurationInSeconds),
            "Title" => mixes.OrderBy(m => m.Title, Grid.Text),
            "Artist" => mixes.OrderBy(m => m.ArtistLine(), Grid.Text).ThenBy(m => m.Title, Grid.Text),
            _ => mixes.OrderByDescending(m => m.Album.CreatedAt),
        };
    }
}

/// <summary>Mixes: every track the server counts as a mix, with "Find in mixes" and the pills All and With a tracklist.</summary>
public sealed partial class MixesPageViewModel : PageViewModel
{
    private readonly MixRows _list;
    private IReadOnlyList<TrackDto> _mixes = [];
    private bool _onlyListed;

    public MixesPageViewModel(ShellViewModel shell) : base(shell)
    {
        _list = new MixRows(shell);
        Filters = [new DiscographyFilter("All", Pick) { IsSelected = true }, new DiscographyFilter("With a tracklist", Pick)];
        Shell.MixesChanged += () =>
        {
            if (_onlyListed) Resort();
            else _list.Relink();
        };
    }

    public override string Heading => "Mixes";
    public override NavSection Section => NavSection.Mixes;
    public override bool HasWash => false;
    public override bool ShowsLibrary => true;
    protected override TimeSpan FreshFor => WholeLibraryFreshFor;
    public override IReadOnlyList<string> SortOrders => ["Recently added", "Longest", "Title", "Artist"];

    public IReadOnlyList<DiscographyFilter> Filters { get; }
    public ObservableCollection<TrackRowViewModel> Rows => _list.Rows;
    [ObservableProperty] private string _find = "";
    [ObservableProperty] private string _countLine = "";

    partial void OnFindChanged(string value) => Resort();

    private void Pick(DiscographyFilter filter)
    {
        _onlyListed = filter != Filters[0];
        foreach (var f in Filters) f.IsSelected = f == filter;
        Resort();
    }

    protected override async Task Load()
    {
        _mixes = await Shell.MixTracks();
        CountLine = _mixes.Count == 1 ? "1 mix" : $"{_mixes.Count} mixes";
        Resort();
    }

    public override void Resort()
    {
        var find = Find.Trim();
        bool Has(string text) => text.Contains(find, StringComparison.CurrentCultureIgnoreCase);
        _list.Show(MixRows.Ordered(_mixes, CurrentSort).Where(m => (!_onlyListed || Shell.MixStateOf(m.Id) is not null)
            && (Has(m.Title) || Has(m.Album.Name) || m.Artists.Any(a => Has(a.Name)))));
    }

    public override void PlayerChanged() => _list.PlayerChanged();
}
