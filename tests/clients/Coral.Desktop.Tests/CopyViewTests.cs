using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// The screens whose copy follows the copy rule (#227), drawn by the real views. The real-server test needs
/// KIRUNA_SERVICE_CORAL_URL and returns at once without it; the fake-data test draws states the server can't show.
/// Both save PNGs to CORAL_VIEW_OUT.
/// </summary>
[Collection(nameof(Snapshots))]
public class CopyViewTests
{
    private static string? Dir => Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");

    [AvaloniaFact]
    public async Task ChangedScreensWithRealMusic()
    {
        if (RealServer.Url is null) return;
        Motion.Override = true;
        var ui = await ViewShell.Create(await RealServer.SignIn(), name: "copy-real");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            var home = Assert.IsType<HomePageViewModel>(shell.CurrentPage);
            Assert.False(home.NoMusic);

            home.Sections.SelectMany(s => s.Cards).First(c => !c.IsPerson).OpenCommand.Execute(null);
            await Settle(shell);
            var album = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
            album.PlayOrPauseCommand.Execute(null);
            shell.NowPlayingOpen = true;
            await Pump(() => shell.Player.RecommendationsLoaded, TimeSpan.FromSeconds(20));
            await Pump(() => false, TimeSpan.FromSeconds(2));
            await Save(window, "copy-now-playing.png");
            shell.NowPlayingOpen = false;

            await Open(shell, new SoundAnalysisPageViewModel(shell));
            await Save(window, "copy-sound-analysis.png");
            await Open(shell, new HiddenTracksPageViewModel(shell));
            await Save(window, "copy-hidden-tracks.png");
            await Open(shell, new FavouritesPageViewModel(shell));
            await Save(window, "copy-favourites.png");
            await Open(shell, new DownloadsPageViewModel(shell));
            await Save(window, "copy-downloads.png");
            var names = new ArtistNamesPageViewModel(shell);
            await Open(shell, names);
            await Save(window, "copy-manage-artists.png");
            if (names.Together.Count > 0)
            {
                names.Together[0].MergeCommand.Execute(null);
                await Pump(() => false, TimeSpan.FromSeconds(1));
                Assert.DoesNotContain("rescan", Assert.IsType<MakeOneArtistDialog>(shell.Modal).Body);
                await Save(window, "copy-make-one-artist-real.png");
                shell.Modal = null;
            }

            var artists = (await ui.Api.Artists(2, 0)).Data;
            shell.OpenMergeDialog(artists.Take(2).Select(a => new NamedArtist(a.Id, a.Name, 3)).ToList());
            await Pump(() => false, TimeSpan.FromSeconds(1));
            Assert.EndsWith("You can undo this in Manage artists.", Assert.IsType<MergeArtistsDialog>(shell.Modal).Body);
            await Save(window, "copy-merge-dialog.png");
            shell.Modal = null;
        }
        finally
        {
            ui.Player.ClearQueue();
            window.Close();
            Motion.Override = null;
        }
    }

    [AvaloniaFact]
    public async Task ChangedStatesWithFakeData()
    {
        Motion.Override = true;
        // A server on this computer (embedded mode): no downloads, so offline shows the card.
        var api = Make.Api();
        api.Base.Returns(new Uri("http://127.0.0.1:5036/"));
        api.FavoriteTracks(Arg.Any<CancellationToken>()).Returns(new PlaylistDto
        {
            Id = Guid.NewGuid(), Name = "Favourites", Description = "", TrackCount = 0, DurationInSeconds = 0, Artworks = [],
            CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch, Tracks = [],
        });
        api.FavoriteAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        api.FavoriteArtists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ArtistListItemDto>>([]));
        var ui = await ViewShell.Create(api, name: "copy-fake");
        var shell = ui.Shell;
        var window = ui.Window();
        try
        {
            shell.GoHomeCommand.Execute(null);
            await Settle(shell);
            Assert.True(Assert.IsType<HomePageViewModel>(shell.CurrentPage).NoMusic);
            Assert.Contains(Texts(window), t => t == "Add the folder on the server that has your music. Coral adds new files from it.");
            await Save(window, "copy-home-no-music.png");

            shell.Offline = true;
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            Assert.True(shell.ShowOfflineCard);
            Assert.Contains(Texts(window), t => t == "Can’t reach 127.0.0.1:5036.");
            await Save(window, "copy-offline-card.png");
            shell.Offline = false;

            var fav = new FavouritesPageViewModel(shell);
            await Open(shell, fav);
            Assert.True(fav.TabEmpty);
            Assert.Contains(Texts(window), t => t.StartsWith("No favourite tracks yet."));
            await Save(window, "copy-favourites-empty-tracks.png");
            fav.Tab = FavouritesTab.Albums;
            await Pump(() => false, TimeSpan.FromMilliseconds(300));
            Assert.Contains(Texts(window), t => t == "No favourite albums yet. Click ♡ on any album.");
            await Save(window, "copy-favourites-empty-albums.png");

            shell.Modal = new AudioEngineDialog(new AudioEngineFailure(AudioEngineProblem.NotFound, "libmpv-2.dll", ["/opt/coral"]), () => { });
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            await Save(window, "copy-audio-engine.png");

            var names = new ArtistNamesPageViewModel(shell);
            ui.Api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames([], [], []));
            await Open(shell, names);
            await Save(window, "copy-manage-artists-none.png");
            names.MakeOne(null);
            Assert.IsType<MakeOneArtistDialog>(shell.Modal).Name = "Bop & Subwave";
            await Pump(() => false, TimeSpan.FromMilliseconds(500));
            await Save(window, "copy-make-one-artist.png");
            shell.Modal = null;
        }
        finally
        {
            window.Close();
            Motion.Override = null;
        }
    }

    private static List<string> Texts(Window window) =>
        window.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible)
            .Select(t => t.Text ?? string.Concat(t.Inlines?.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text) ?? [])).ToList();

    private static async Task Open(ShellViewModel shell, PageViewModel page)
    {
        shell.Navigate(page);
        await Settle(shell);
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(1));
    }

    private static async Task Save(Window window, string name)
    {
        if (Dir is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
    }

    private static async Task Pump(Func<bool> until, TimeSpan max)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
