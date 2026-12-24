using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The artist page as the web draws it: the count line, other artists by name as links, and in a window the rows'
/// hover reaching past the cover's edge while the list scrolls, and the small bar. In the grid a cover opens the
/// album page, and back returns to the same view, type and scroll position.
/// </summary>
[Collection(nameof(Snapshots))]
public class ArtistPageTests
{
    private static readonly SimpleArtistDto Me = new() { Id = Guid.NewGuid(), Name = "Lenzman", Favorited = false };
    private static readonly SimpleArtistDto Guest = new() { Id = Guid.NewGuid(), Name = "SpectraSoul", Favorited = false };
    private static readonly SimpleArtistDto Singer = new() { Id = Guid.NewGuid(), Name = "Riya", Favorited = false };

    private static SimpleAlbumDto Release(string name, int year, AlbumType type, params SimpleArtistDto[] artists) => new()
    {
        Id = Guid.NewGuid(), Name = name, ReleaseYear = year, Type = type, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false, Artists = artists,
    };

    private static readonly SimpleAlbumDto Solo = Release("Earth Sounds", 2023, AlbumType.Album, Me);
    private static readonly SimpleAlbumDto Together = Release("Bluebird", 2021, AlbumType.EP, Me, Guest);
    private static readonly SimpleAlbumDto Single = Release("Starlight", 2020, AlbumType.Single, Me);

    /// <summary>Earth Sounds: 12 tracks by Lenzman alone, then one with Riya. Bluebird: two by Lenzman and SpectraSoul.</summary>
    private static ICoralApi Api()
    {
        var api = Make.Api();
        api.Artist(Me.Id, Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = Me.Id, Name = Me.Name, Favorited = false, Releases = [Solo, Together, Single], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        AlbumDto Album(SimpleAlbumDto a, IEnumerable<SimpleTrackDto> tracks) => new()
        {
            Id = a.Id, Name = a.Name, ReleaseYear = a.ReleaseYear, CreatedAt = a.CreatedAt, Favorited = false, Genres = [], Type = a.Type,
            Artists = a.Artists, Tracks = tracks.ToList(),
        };
        SimpleTrackDto Track(SimpleAlbumDto a, int n, params SimpleArtistDto[] by) => Make.Track($"{a.Name} {n}", a.Id) with
        {
            TrackNumber = n, Artists = by.Select(x => new ArtistWithRoleDto { Id = x.Id, Name = x.Name, Favorited = false, Role = ArtistRole.Main }).ToList(),
        };
        api.Album(Solo.Id, Arg.Any<CancellationToken>()).Returns(Album(Solo, Enumerable.Range(1, 12).Select(n => Track(Solo, n, Me)).Append(Track(Solo, 13, Me, Singer))));
        api.Album(Together.Id, Arg.Any<CancellationToken>()).Returns(Album(Together, [Track(Together, 1, Me, Guest), Track(Together, 2, Me, Guest)]));
        api.Album(Single.Id, Arg.Any<CancellationToken>()).Returns(Album(Single, [Track(Single, 1, Me)]));
        return api;
    }

    private static async Task<(ViewShell Ui, ArtistPageViewModel Page)> Open()
    {
        var ui = await ViewShell.Create(Api(), name: "artist-page");
        ui.Shell.OpenArtist(Me.Id, Me.Name);
        var page = Assert.IsType<ArtistPageViewModel>(ui.Shell.CurrentPage);
        await ServerModeViewTests.Pump(() => page is { IsLoading: false } && Blocks(page).All(b => b.Rows.Count > 0), TimeSpan.FromSeconds(5));
        return (ui, page);
    }

    private static IEnumerable<ReleaseTracksViewModel> Blocks(ArtistPageViewModel page) => page.Releases.SelectMany(s => s.Rows.OfType<ReleaseTracksViewModel>());

    [AvaloniaFact]
    public async Task OwnReleasesAreCountedAndOtherArtistsNamed()
    {
        var (ui, page) = await Open();
        Assert.Equal("1 album · 1 EP · 1 single", page.Counts);
        var solo = Blocks(page).Single(b => b.Id == Solo.Id);
        Assert.False(solo.HasLinks);
        Assert.Equal("2023 · 13 tracks · 43 min", solo.LineRest);
        // Only the track that isn't by Lenzman alone names its artists.
        Assert.Equal([12], solo.Rows.Select((r, i) => (r, i)).Where(x => x.r.HasSubtitleLinks).Select(x => x.i));
        Assert.Equal(["Lenzman", "Riya"], solo.Rows[12].SubtitleLinks.Select(l => l.Name));

        var together = Blocks(page).Single(b => b.Id == Together.Id);
        Assert.Equal("with ", together.LinesBefore);
        Assert.Equal(["SpectraSoul"], together.Links.Select(l => l.Name));
        Assert.StartsWith(" · 2021 · 2 tracks", together.LineRest);
        Assert.All(together.Rows, r => Assert.Equal(["Lenzman", "SpectraSoul"], r.SubtitleLinks.Select(l => l.Name)));
        together.Links[0].OpenCommand.Execute(null);
        Assert.Equal(Guest.Id, Assert.IsType<ArtistPageViewModel>(ui.Shell.CurrentPage).Id);
    }

    [AvaloniaFact]
    public async Task TheHoverReachesPastTheCoverWhileTheListScrolls()
    {
        var (ui, page) = await Open();
        var window = ui.Window(1440, 700);
        try
        {
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
            var mini = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "MiniBar");
            Assert.False(mini.IsVisible);

            // Scrolled into Earth Sounds' tracks: the small bar shows it under the top bar.
            scroller.Offset = new Vector(0, 700);
            await ServerModeViewTests.Pump(() => mini.IsVisible, TimeSpan.FromSeconds(2));
            Assert.True(mini.IsVisible);
            Assert.Equal(Solo.Id, Assert.IsType<ReleaseTracksViewModel>(mini.DataContext).Id);
            Assert.Equal(64, mini.TranslatePoint(new Point(0, 0), scroller)!.Value.Y, 0.5);

            var cover = window.GetVisualDescendants().OfType<ReleaseTracksView>().First(v => v.DataContext == Blocks(page).First())
                .GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("coverLink"));
            var row = window.GetVisualDescendants().OfType<Button>()
                .First(b => b.Classes.Contains("tr") && b.TranslatePoint(new Point(0, 0), scroller) is { Y: > 300 and < 500 });
            window.MouseMove(row.TranslatePoint(new Point(row.Bounds.Width / 2, 26), window)!.Value, RawInputModifiers.None);
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.True(row.IsPointerOver);

            // 12 past the cover's left edge, and as far past the right; no parent cuts it off.
            var rowLeft = row.TranslatePoint(new Point(0, 0), window)!.Value.X;
            Assert.Equal(cover.TranslatePoint(new Point(0, 0), window)!.Value.X - 12, rowLeft, 0.5);
            foreach (var parent in row.GetVisualAncestors().OfType<Visual>().TakeWhile(v => v is not ScrollViewer).Where(v => v.ClipToBounds))
            {
                var inParent = row.TranslatePoint(new Point(0, 0), parent)!.Value;
                Assert.True(inParent.X >= 0 && inParent.X + row.Bounds.Width <= parent.Bounds.Width + 0.5,
                    $"{parent.GetType().Name} cuts the row's highlight");
            }

            // Back at the top, the bar goes.
            scroller.Offset = new Vector(0, 0);
            await ServerModeViewTests.Pump(() => !mini.IsVisible, TimeSpan.FromSeconds(2));
            Assert.False(mini.IsVisible);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheGridOpensTheAlbumAndBackKeepsThePlace()
    {
        var (ui, page) = await Open();
        var window = ui.Window(1440, 420);
        try
        {
            page.ListView = false;
            page.Filters.First(f => f.Title == "EPs").PickCommand.Execute(null);
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
            scroller.Offset = new Vector(0, 80);
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(200));
            Assert.Equal(80, scroller.Offset.Y, 0.5);

            var card = window.GetVisualDescendants().OfType<Button>().Single(b => b.Classes.Contains("card") && b.IsEffectivelyVisible);
            card.Command!.Execute(null);
            Assert.Equal(Together.Id, Assert.IsType<AlbumPageViewModel>(ui.Shell.CurrentPage).Id);
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Equal(0, scroller.Offset.Y, 0.5);

            ui.Shell.GoBackCommand.Execute(null);
            Assert.Same(page, ui.Shell.CurrentPage);
            await ServerModeViewTests.Pump(() => Math.Abs(scroller.Offset.Y - 80) < 0.5, TimeSpan.FromSeconds(2));
            Assert.Equal(80, scroller.Offset.Y, 0.5);
            Assert.False(page.ListView);
            Assert.Equal("EPs", page.Filters.Single(f => f.IsSelected).Title);
            Assert.Equal([Together.Name], window.GetVisualDescendants().OfType<CardTile>().Where(c => c.IsEffectivelyVisible)
                .Select(c => Assert.IsType<CardViewModel>(c.DataContext).Title));
        }
        finally
        {
            window.Close();
        }
    }
}
