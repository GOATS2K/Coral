using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Every button a screen reader can reach has a name. A button with an icon or a panel inside and no
/// AutomationProperties.Name reads as "Avalonia.Controls.StackPanel".
/// </summary>
[Collection(nameof(Snapshots))]
public class ButtonNameTests
{
    private static readonly SimpleArtistDto Tidal = new() { Id = Guid.NewGuid(), Name = "Tidal Lines", Favorited = false };

    private static readonly SimpleAlbumDto LowTide = new()
    {
        Id = Guid.NewGuid(), Name = "Low Tide", ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = true, Artists = [Tidal],
    };

    private static readonly IReadOnlyList<SimpleTrackDto> Songs = [Make.Track("Low Tide 1", LowTide.Id), Make.Track("Low Tide 2", LowTide.Id)];

    private static readonly PlaylistDto NightDrive = new()
    {
        Id = Guid.NewGuid(), Name = "Night Drive", Description = "", TrackCount = 2, DurationInSeconds = 400, Artworks = [],
        CreatedAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now,
        Tracks = Songs.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = DateTimeOffset.Now, Track = t }).ToList(),
    };

    /// <summary>One artist with one album of two tracks, and a playlist, on every page.</summary>
    private static ICoralApi Library()
    {
        var api = Make.Api(admin: true);
        IReadOnlyList<SimpleAlbumDto> albums = [LowTide];
        IReadOnlyList<ArtistListItemDto> artists = [new() { Id = Tidal.Id, Name = Tidal.Name, Favorited = false, ReleaseCount = 1 }];
        IReadOnlyList<TrackDto> tracks = Songs.Select(t => new TrackDto
        {
            Id = t.Id, Title = t.Title, DurationInSeconds = 200, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists, Album = LowTide,
            Genres = [], Favorited = false, Format = t.Format,
        }).ToList();
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(albums);
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(albums);
        api.MostPlayedAlbums(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(albums);
        api.AlbumRecommendations(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([]);
        api.RecommendationsForAlbum(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns([]);
        api.RecommendationsForPlaylist(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Songs);
        api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(
        [
            new RecentlyPlayedDto
            {
                Kind = RecentlyPlayedKind.Album, Id = LowTide.Id, Name = LowTide.Name, Subtitle = Tidal.Name, Artworks = [], LastPlayedAt = DateTimeOffset.Now,
            },
        ]);
        api.Artists(Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(
            new ArtistListItemDtoPaginatedQuery { AvailableRecords = 1, TotalRecords = 1, ResultCount = 1, Data = artists });
        api.AllTracks(Arg.Any<CancellationToken>()).Returns(tracks);
        Make.ServeTracks(api, tracks.Select(t => t.Simple()).ToList());
        api.Playlists(Arg.Any<CancellationToken>()).Returns(
        [
            new PlaylistSummaryDto
            {
                Id = NightDrive.Id, Name = NightDrive.Name, Description = "", TrackCount = 2, DurationInSeconds = 400, Artworks = [],
                CreatedAt = DateTimeOffset.Now, UpdatedAt = DateTimeOffset.Now,
            },
        ]);
        api.Playlist(NightDrive.Id, Arg.Any<CancellationToken>()).Returns(NightDrive);
        api.FavoritesSummary(Arg.Any<CancellationToken>()).Returns(new FavoritesSummaryDto { Tracks = 2, Albums = 1, Artists = 1 });
        api.FavoriteTracks(Arg.Any<CancellationToken>()).Returns(NightDrive);
        api.FavoriteAlbums(Arg.Any<CancellationToken>()).Returns(albums);
        api.FavoriteArtists(Arg.Any<CancellationToken>()).Returns(artists);
        api.Artist(Tidal.Id, Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = Tidal.Id, Name = Tidal.Name, Favorited = false, Releases = albums, FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(
            new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        api.Album(LowTide.Id, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = LowTide.Id, Name = LowTide.Name, ReleaseYear = 2024, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [],
            Artists = [Tidal], Tracks = Songs,
        });
        api.Search(Arg.Any<string>(), Arg.Any<SearchType>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(new SearchResult
        {
            Artists = [Tidal], Albums = albums, Tracks = tracks, TotalArtists = 1, TotalAlbums = 1, TotalTracks = 2,
        });
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(
            [new MusicFolderDto { Id = Guid.NewGuid(), Path = "/music", TrackCount = 2, LastScan = DateTimeOffset.Now }]);
        api.SoundAnalysis(Arg.Any<CancellationToken>()).Returns(new SoundAnalysisStatusDto
        {
            TotalTracks = 2, AnalysedTracks = 2, FailedTracks = 0, RemainingTracks = 0, Analysing = false, MaxConcurrentInstances = 2, CpuCores = 8,
        });
        api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames([], [], []));
        api.ExcludedTracks(Arg.Any<CancellationToken>()).Returns([new ExcludedTrackDto { Track = Songs[1], ExcludedAt = DateTimeOffset.Now }]);
        api.Devices(Arg.Any<CancellationToken>()).Returns(
        [
            new DeviceDto
            {
                Id = Guid.NewGuid(), Name = "Laptop", Type = default, Os = default, LastSeenAt = DateTimeOffset.Now, HasActiveSession = true, IsCurrent = false,
            },
        ]);
        return api;
    }

    private static IReadOnlyList<string> Names(Window window) => window.GetVisualDescendants().OfType<Button>()
        .Where(b => b.IsEffectivelyVisible && b.TemplatedParent is null)
        .Select(b => ControlAutomationPeer.CreatePeerForElement(b).GetName() ?? "").ToList();

    private static async Task Settle(ShellViewModel shell)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(5);
        var page = shell.CurrentPage!;
        await page.EnsureLoaded();
        do
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(10);
        } while (page.IsLoading && DateTime.UtcNow < end);
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    [AvaloniaTheory]
    [InlineData(1440)]
    [InlineData(950)] // the tablet layout: the icon rail
    public async Task EveryButtonOnTheMainPagesHasAName(int width)
    {
        var ui = await ViewShell.Create(Library(), name: "button-names");
        var shell = ui.Shell;
        var window = ui.Window(width);
        var bad = new List<string>();
        try
        {
            shell.Play(Songs, 0, null);
            shell.NowPlayingOpen = width > 1024;

            // One name each page must show, so a page that never loaded can't pass.
            async Task Check(string page, string shows)
            {
                await Settle(shell);
                var names = Names(window);
                Assert.True(names.Contains(shows), $"{page} has no button \"{shows}\": {string.Join(", ", names.Distinct())}");
                bad.AddRange(names.Where(n => n.Length == 0 || n.StartsWith("Avalonia.") || n.StartsWith("Coral.Desktop.")).Select(n => $"{page}: \"{n}\""));
            }

            async Task Open(PageViewModel page, string shows)
            {
                shell.Navigate(page);
                await Check(page.GetType().Name, shows);
            }

            await Open(new HomePageViewModel(shell), "Low Tide");
            await Open(new AlbumsPageViewModel(shell), "Low Tide");
            shell.CurrentPage!.ListView = true;
            shell.CurrentPage.Resort();
            await Check("Albums as a list", "Low Tide");
            shell.CurrentPage.ListView = false;
            await Open(new ArtistsPageViewModel(shell), "Tidal Lines");
            await Open(new TracksPageViewModel(shell), "Low Tide 1");
            await Open(new PlaylistsPageViewModel(shell), "Night Drive");
            await Open(new AlbumPageViewModel(shell, LowTide.Id), "Low Tide 2");
            await Open(new ArtistPageViewModel(shell, Tidal.Id, Tidal.Name), "Low Tide");
            await Open(new DiscographyPageViewModel(shell, Tidal.Id, Tidal.Name), "Low Tide");
            await Open(new PlaylistPageViewModel(shell, NightDrive.Id, NightDrive.Name), "Low Tide 2");
            await Open(new FavouritesPageViewModel(shell), "Low Tide 1");
            await Open(new RecentlyPlayedPageViewModel(shell), "Low Tide");
            await Open(new QueuePageViewModel(shell), "Low Tide 2");
            await Open(new DownloadsPageViewModel(shell), "New downloads");
            await Open(new SettingsPageViewModel(shell), "Music folders");
            await Open(new AccountPageViewModel(shell), "Back");
            await Open(new SessionsPageViewModel(shell), "Back");
            await Open(new MusicFoldersPageViewModel(shell), "Back");
            await Open(new SoundAnalysisPageViewModel(shell), "More at once");
            await Open(new HiddenTracksPageViewModel(shell), "Back");
            await Open(new ArtistNamesPageViewModel(shell), "Back");
        }
        finally
        {
            window.Close();
        }
        Assert.Empty(bad.Distinct());
    }

    [AvaloniaTheory]
    [InlineData(typeof(WelcomeView))]
    [InlineData(typeof(SignInView))]
    [InlineData(typeof(SetupView))]
    public async Task EveryButtonBeforeTheAppHasAName(Type view)
    {
        var shell = (await ViewShell.Create()).Shell;
        var content = (Control)Activator.CreateInstance(view)!;
        content.DataContext = view == typeof(SignInView) ? shell.SignIn : view == typeof(SetupView) ? shell.Setup : shell.Welcome;
        var window = new Window { Content = content, Width = 1000, Height = 700 };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var names = Names(window);
            Assert.NotEmpty(names);
            Assert.DoesNotContain(names, n => n.Length == 0 || n.StartsWith("Avalonia.") || n.StartsWith("Coral.Desktop."));
        }
        finally
        {
            window.Close();
        }
    }
}
