using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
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

    private static async Task<(ViewShell Ui, ArtistPageViewModel Page)> Open(IAudioEngine? engine = null)
    {
        var ui = await ViewShell.Create(Api(), engine, name: "artist-page");
        ui.Shell.OpenArtist(Me.Id, Me.Name);
        var page = Assert.IsType<ArtistPageViewModel>(ui.Shell.CurrentPage);
        await ServerModeViewTests.Pump(() => page is { IsLoading: false } && Blocks(page).Any(), TimeSpan.FromSeconds(5));
        // In a window a block loads once it is near; here every one loads.
        foreach (var block in Blocks(page)) await page.LoadBlock(block);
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

            // Scrolled into Earth Sounds' tracks: the pill bar shows under the top bar, and the small bar shows Earth
            // Sounds under it.
            var pills = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PillBar");
            scroller.Offset = new Vector(0, 700);
            await ServerModeViewTests.Pump(() => mini.IsVisible, TimeSpan.FromSeconds(2));
            Assert.True(mini.IsVisible);
            Assert.True(pills.IsVisible);
            Assert.Equal(Solo.Id, Assert.IsType<ReleaseTracksViewModel>(mini.DataContext).Id);
            Assert.Equal(TopBar(window), pills.TranslatePoint(new Point(0, 0), scroller)!.Value.Y, 0.5);
            Assert.Equal(TopBar(window) + 56, mini.TranslatePoint(new Point(0, 0), scroller)!.Value.Y, 0.5);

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

    private static ScrollViewer Scroller(Window window) => window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
    private static Border Bar(Window window, string name) => window.GetVisualDescendants().OfType<Border>().First(b => b.Name == name);
    private static double TopIn(Visual v, Visual of) => v.TranslatePoint(default, of)!.Value.Y;
    /// <summary>The top bar's height: 64, more on Windows, where the window's title buttons sit in it.</summary>
    private static double TopBar(Window window) => window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "TopBar").Bounds.Height;

    [AvaloniaFact]
    public async Task ThePillBarStaysInReachAndAPickKeepsItWhereItIs()
    {
        var (ui, page) = await Open();
        var window = ui.Window(1440, 700);
        try
        {
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            var scroller = Scroller(window);
            var pillBar = Bar(window, "PillBar");
            Assert.False(pillBar.IsVisible);
            scroller.Offset = new Vector(0, 700);
            await ServerModeViewTests.Pump(() => pillBar.IsVisible, TimeSpan.FromSeconds(2));
            Assert.Equal(TopBar(window), TopIn(pillBar, scroller), 0.5);
            // The ground goes on under each bar's hairline, so no track shows through it.
            foreach (var name in new[] { "TopBar", "PillBar", "MiniBar" })
                Assert.Equal(Avalonia.Media.BackgroundSizing.OuterBorderEdge, window.GetVisualDescendants().OfType<Border>().First(b => b.Name == name).BackgroundSizing);

            // A pick in the pill bar: the type changes, and the page scrolls so the pills stay under the top bar.
            var albums = pillBar.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == "Albums");
            albums.Command!.Execute(null);
            Assert.Equal("Albums", page.Filters.Single(f => f.IsSelected).Title);
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            var pills = window.GetVisualDescendants().OfType<ItemsControl>().First(c => c.Name == "Pills");
            Assert.Equal(TopBar(window), TopIn(pills, scroller), 0.5);
            Assert.True(pillBar.IsVisible);
            Assert.Equal([Solo.Id], window.GetVisualDescendants().OfType<ReleaseTracksView>()
                .Select(v => Assert.IsType<ReleaseTracksViewModel>(v.DataContext).Id));

            // The scroll bar stays above both bars and keeps its clicks at their height.
            var bar = scroller.GetVisualDescendants().OfType<ScrollBar>().First(b => b.Name == "PART_VerticalScrollBar");
            var at = new Point(bar.TranslatePoint(default, window)!.Value.X + 3, TopIn(pillBar, window) + 20);
            Assert.NotNull(window.InputHitTest(at) is Visual hit ? hit.FindAncestorOfType<ScrollBar>(includeSelf: true) : null);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task SeeDiscographyOpensThePageAtItsHeading()
    {
        var ui = await ViewShell.Create(Api(), name: "artist-page");
        var window = ui.Window(1440, 500);
        try
        {
            ui.Shell.OpenArtist(Me.Id, Me.Name, atDiscography: true);
            TextBlock? Heading() => window.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Name == "DiscographyHeading" && t.IsEffectivelyVisible);
            await ServerModeViewTests.Pump(() => Heading() is not null, TimeSpan.FromSeconds(5));
            var heading = Heading()!;
            var scroller = Scroller(window);
            await ServerModeViewTests.Pump(() => Math.Abs(TopIn(heading, scroller) - TopBar(window) - 24) < 1, TimeSpan.FromSeconds(2));
            Assert.Equal(TopBar(window) + 24, TopIn(heading, scroller), 1);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task OnlyTheReleasesNearTheWindowAreBuiltAndLoad()
    {
        var releases = Enumerable.Range(0, 60).Select(i => Release($"LP {i}", 1960 + i, AlbumType.Album, Me)).ToList();
        var api = Make.Api();
        api.Artist(Me.Id, Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = Me.Id, Name = Me.Name, Favorited = false, Releases = releases, FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        var newest = releases.AsEnumerable().Reverse().ToList();
        api.Discography(Me.Id, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var data = newest.Skip(c.ArgAt<int>(1)).Take(c.ArgAt<int>(2)).Select(a => new AlbumDto
            {
                Id = a.Id, Name = a.Name, ReleaseYear = a.ReleaseYear, CreatedAt = a.CreatedAt, Favorited = false, Genres = [], Type = a.Type,
                Artists = a.Artists, Tracks = Enumerable.Range(1, 10).Select(n => Make.Track($"{a.Name} {n}", a.Id) with { TrackNumber = n }).ToList(),
            }).ToList();
            return new AlbumDtoPaginatedQuery { Data = data, TotalRecords = 60, ResultCount = data.Count, AvailableRecords = 0 };
        });
        var ui = await ViewShell.Create(api, name: "artist-page");
        var window = ui.Window(1440, 900);
        try
        {
            ui.Shell.OpenArtist(Me.Id, Me.Name);
            await ServerModeViewTests.Pump(() => window.GetVisualDescendants().OfType<TrackNumberRow>().Any(), TimeSpan.FromSeconds(5));
            await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.InRange(window.GetVisualDescendants().OfType<ReleaseTracksView>().Count(), 1, 10);
            await api.Received(1).Discography(Me.Id, 0, 20, Arg.Any<CancellationToken>());
            await api.DidNotReceive().Discography(Me.Id, 40, 20, Arg.Any<CancellationToken>());
            await api.DidNotReceiveWithAnyArgs().Album(default, default);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheChosenViewIsRemembered()
    {
        var (ui, page) = await Open();
        Assert.True(page.ListView);
        page.ShowGridCommand.Execute(null);
        Assert.True(ui.Shell.Prefs.ArtistGrid);
        ui.Shell.OpenArtist(Me.Id, Me.Name);
        var again = Assert.IsType<ArtistPageViewModel>(ui.Shell.CurrentPage);
        await ServerModeViewTests.Pump(() => again is { IsLoading: false } && again.HasReleases, TimeSpan.FromSeconds(5));
        Assert.False(again.ListView);
        again.ShowListCommand.Execute(null);
        Assert.False(ui.Shell.Prefs.ArtistGrid);
    }

    [AvaloniaFact]
    public async Task AReleasesPlayPausesItWhileItPlays()
    {
        var engine = new FakeEngine();
        var (ui, page) = await Open(engine);
        var player = ui.Shell.Player;
        var solo = Blocks(page).Single(b => b.Id == Solo.Id);
        Assert.Equal("Play Earth Sounds", solo.PlayName);
        Assert.False(solo.ShowsPause);

        // A later track plays (a click on its row), so a restart would show. The engine says it loaded and plays.
        solo.Rows[4].PlayCommand.Execute(null);
        player.Handle(new EngineEvent.FileLoaded());
        player.Handle(new EngineEvent.Idle(false));
        Assert.True(solo.ShowsPause);
        Assert.Equal("Pause Earth Sounds", solo.PlayName);
        Assert.Equal("Pause", solo.PlayTip);
        var playing = player.Current!.Track.Id;
        Assert.Equal(solo.Rows[4].Track.Id, playing);

        // Its Play again: it pauses where it is and doesn't start over.
        engine.Calls.Clear();
        await solo.PlayCommand.ExecuteAsync(null);
        Assert.Equal(["pause"], engine.Calls);
        player.Handle(new EngineEvent.Pause(true));
        Assert.False(solo.ShowsPause);
        Assert.Equal("Play Earth Sounds", solo.PlayName);
        Assert.Equal(playing, player.Current!.Track.Id);
        // The other releases say Play.
        Assert.All(Blocks(page).Where(b => b != solo), b => Assert.False(b.ShowsPause));

        // And again: it goes on from there.
        engine.Calls.Clear();
        await solo.PlayCommand.ExecuteAsync(null);
        Assert.Equal(["play"], engine.Calls);
        player.Handle(new EngineEvent.Pause(false));
        Assert.True(solo.ShowsPause);
        Assert.Equal(playing, player.Current!.Track.Id);
    }

    [AvaloniaFact]
    public async Task AnArtistAlwaysOpensAtTheTop()
    {
        // The artist comes after the page is on screen, as from a real server.
        var api = Api();
        var artist = await api.Artist(Me.Id);
        api.Artist(Me.Id, Arg.Any<CancellationToken>()).Returns(async _ => { await Task.Delay(150); return artist; });
        var ui = await ViewShell.Create(api, name: "artist-page");
        var window = ui.Window(1440, 700);
        try
        {
            var scroller = Scroller(window);
            for (var i = 0; i < 6; i++)
            {
                // From another page scrolled down, as from Albums or an album page.
                ui.Shell.OpenAlbum(Solo.Id);
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(200));
                scroller.Offset = new Vector(0, 300);
                ui.Shell.OpenArtist(Me.Id, Me.Name);
                var page = Assert.IsType<ArtistPageViewModel>(ui.Shell.CurrentPage);
                await ServerModeViewTests.Pump(() => page is { IsLoading: false, HasReleases: true }, TimeSpan.FromSeconds(5));
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(400));
                Assert.Equal(0, scroller.Offset.Y, 0.5);
            }
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>An artist with <paramref name="count"/> releases of 10 tracks, every 7th on two discs, paged as the server does.</summary>
    private static ICoralApi ManyApi(int count)
    {
        var releases = Enumerable.Range(0, count).Select(i => Release($"LP {i}", 2400 - i, AlbumType.Album, Me) with
        {
            TrackCount = 10, DiscCount = i % 7 == 3 ? 2 : 1,
        }).ToList();
        var api = Make.Api();
        api.Artist(Me.Id, Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = Me.Id, Name = Me.Name, Favorited = false, Releases = releases, FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        AlbumDto Full(SimpleAlbumDto a) => new()
        {
            Id = a.Id, Name = a.Name, ReleaseYear = a.ReleaseYear, CreatedAt = a.CreatedAt, Favorited = false, Genres = [], Type = a.Type,
            Artists = a.Artists, TrackCount = 10, DiscCount = a.DiscCount,
            Tracks = Enumerable.Range(1, 10).Select(n => Make.Track($"{a.Name} {n}", a.Id) with
            {
                TrackNumber = n, DiscNumber = a.DiscCount == 2 && n > 5 ? 2 : 1, SortIndex = n,
            }).ToList(),
        };
        api.Discography(Me.Id, Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(c =>
        {
            var data = releases.Skip(c.ArgAt<int>(1)).Take(c.ArgAt<int>(2)).Select(Full).ToList();
            return new AlbumDtoPaginatedQuery { Data = data, TotalRecords = count, ResultCount = data.Count, AvailableRecords = 0 };
        });
        api.Album(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(c => Full(releases.Single(r => r.Id == c.ArgAt<Guid>(0))));
        return api;
    }

    [AvaloniaFact]
    public async Task EveryReleaseHasItsRealHeightAndBackFindsTheSameRelease()
    {
        var ui = await ViewShell.Create(ManyApi(200), name: "artist-page");
        var window = ui.Window(1440, 900);
        try
        {
            ui.Shell.OpenArtist(Me.Id, Me.Name);
            await ServerModeViewTests.Pump(() => window.GetVisualDescendants().OfType<TrackNumberRow>().Any(), TimeSpan.FromSeconds(5));
            var scroller = Scroller(window);
            var extent = scroller.Extent.Height;
            foreach (var y in new[] { 15000.0, 40000.0 })
            {
                scroller.Offset = new Vector(0, y);
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(500));
                // The page's length is the real one: scrolling, drawing and loading don't change it.
                Assert.Equal(extent, scroller.Extent.Height, 0.5);
                Assert.Equal(y, scroller.Offset.Y, 0.5);
                var block = window.GetVisualDescendants().OfType<ReleaseTracksView>()
                    .First(v => v.TranslatePoint(default, scroller)!.Value.Y is var top && top <= 300 && top + v.Bounds.Height > 300);
                var release = Assert.IsType<ReleaseTracksViewModel>(block.DataContext);
                var at = block.TranslatePoint(default, scroller)!.Value.Y;
                // Every drawn release (one disc or two) is as tall as its tracks said before it was drawn.
                var drawn = window.GetVisualDescendants().OfType<ReleaseTracksView>().Where(v => v.DataContext is ReleaseTracksViewModel { Rows.Count: > 0 }).ToList();
                Assert.Contains(drawn, v => v.DataContext is ReleaseTracksViewModel { Rows: var rows } && rows.Any(r => r.DiscHeader is not null));
                foreach (var v in drawn) Assert.Equal(((ReleaseTracksViewModel)v.DataContext!).Estimated, v.Bounds.Height, 0.5);

                release.GoToAlbumCommand.Execute(null);
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
                ui.Shell.GoBackCommand.Execute(null);
                await ServerModeViewTests.Pump(() => Math.Abs(scroller.Offset.Y - y) < 0.5, TimeSpan.FromSeconds(3));
                await ServerModeViewTests.Pump(() => false, TimeSpan.FromMilliseconds(300));
                Assert.Equal(y, scroller.Offset.Y, 0.5);
                var again = window.GetVisualDescendants().OfType<ReleaseTracksView>().Single(v => v.DataContext == release);
                Assert.Equal(at, again.TranslatePoint(default, scroller)!.Value.Y, 0.5);
            }
        }
        finally
        {
            window.Close();
        }
    }
}
