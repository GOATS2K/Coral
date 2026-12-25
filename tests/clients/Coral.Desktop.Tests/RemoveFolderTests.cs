using System.Net;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Removing a music folder, and the greyed rows of its tracks in playlists and Favourites (#505).</summary>
[Collection(nameof(Snapshots))]
public class RemoveFolderTests
{
    private static readonly MusicFolderDto Folder = new() { Id = Guid.NewGuid(), Path = "/music", TrackCount = 596, LastScan = DateTimeOffset.UnixEpoch };

    private static GonePlaylistTrackDto Gone(int position, string title, bool file = false) => new()
    {
        Id = Guid.NewGuid(), TrackId = Guid.NewGuid(), Position = position, AddedAt = DateTimeOffset.UnixEpoch, Title = title, Artist = "Burial", DurationInSeconds = 239, FileGone = file,
    };

    private static PlaylistDto List(Guid id, SimpleTrackDto[] tracks, int[] at, params GonePlaylistTrackDto[] gone) => new()
    {
        Id = id, Name = "Late night", Description = "", TrackCount = tracks.Length, DurationInSeconds = tracks.Sum(t => t.DurationInSeconds), Artworks = [],
        CreatedAt = DateTimeOffset.UnixEpoch, UpdatedAt = DateTimeOffset.UnixEpoch, Gone = gone,
        Tracks = tracks.Select((t, i) => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = at[i], AddedAt = DateTimeOffset.UnixEpoch, Track = t }).ToList(),
    };

    [AvaloniaFact]
    public async Task RemoveAsksWithTheNumbers_AndTheRowFollowsIt()
    {
        var api = Make.Api();
        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>([Folder]));
        var counted = new TaskCompletionSource<FolderRemoval>();
        api.CountRemoval(Folder.Id, Arg.Any<CancellationToken>()).Returns(counted.Task);
        var ui = await ViewShell.Create(api, name: "remove-folder");
        var page = new MusicFoldersPageViewModel(ui.Shell);
        ui.Shell.CurrentPage = page;
        await page.Reload();
        page.OpenCommand.Execute(page.Folders[0]);
        var options = Assert.IsType<MusicFolderDialog>(ui.Shell.Modal);
        options.RemoveCommand.Execute(null);
        var dialog = Assert.IsType<RemoveFolderDialog>(ui.Shell.Modal);
        Assert.False(dialog.ConfirmCommand.CanExecute(null));
        counted.SetResult(new FolderRemoval { Tracks = 596, Albums = 31 });
        await ServerModeViewTests.Pump(() => dialog.ConfirmCommand.CanExecute(null), TimeSpan.FromSeconds(5));
        Assert.Equal("596 tracks and 31 albums leave Coral. In playlists the tracks stay, greyed out. The files stay on the disk.", dialog.Leaves);
        Assert.True(dialog.HasTracks);

        ui.Shell.CloseModalCommand.Execute(null);
        Assert.Same(options, ui.Shell.Modal);
        await api.DidNotReceiveWithAnyArgs().RemoveMusicFolder(default, default);
        options.RemoveCommand.Execute(null);
        dialog = (RemoveFolderDialog)ui.Shell.Modal!;

        api.RemoveMusicFolder(Folder.Id, Arg.Any<CancellationToken>()).Returns(
            Task.FromException(new CoralApiException(new ApiError { Error = "Coral doesn’t have this music folder." }, HttpStatusCode.NotFound)), Task.CompletedTask);
        await dialog.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("Coral doesn’t have this music folder.", dialog.Message);
        Assert.Same(dialog, ui.Shell.Modal);

        api.MusicFolders(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<MusicFolderDto>>([Folder with { Removing = true }]));
        await dialog.ConfirmCommand.ExecuteAsync(null);
        Assert.Null(ui.Shell.Modal);
        Assert.Equal(("Removing", true), (page.Folders[0].Detail, page.Folders[0].Removing));
        page.OpenCommand.Execute(page.Folders[0]);
        Assert.Null(ui.Shell.Modal);
    }

    [Theory]
    [InlineData(1, 0, "1 track leaves Coral. In playlists the track stays, greyed out. The files stay on the disk.")]
    [InlineData(1, 1, "1 track and 1 album leave Coral. In playlists the track stays, greyed out. The files stay on the disk.")]
    [InlineData(0, 0, "The files stay on the disk.")]
    public void TheQuestionCounts(int tracks, int albums, string text) =>
        Assert.Equal(text, new RemoveFolderDialog(Make.Api(), Folder, () => Task.CompletedTask, null) { Removal = new FolderRemoval { Tracks = tracks, Albums = albums } }.Leaves);

    [AvaloniaFact]
    public async Task GreyedRows_KeepTheirPlace_AndNeverPlay()
    {
        var api = Make.Api();
        var id = Guid.NewGuid();
        var (one, two) = (Make.Track("One"), Make.Track("Two"));
        var (first, last) = (Gone(1, "Near Dark"), Gone(3, "Alone", file: true));
        api.Playlist(id, Arg.Any<CancellationToken>()).Returns(List(id, [one, two], [0, 2], last, first));
        api.RecommendationsForPlaylist(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
        var ui = await ViewShell.Create(api, name: "gone-rows");
        var window = ui.Window();
        try
        {
            var page = new PlaylistPageViewModel(ui.Shell, id, "Late night");
            ui.Shell.CurrentPage = page;
            await page.Reload();
            Assert.Equal(["One", "Near Dark", "Two", "Alone"], page.Tracks.Select(r => r.Title));
            Assert.StartsWith("Playlist · 4 tracks", page.Details);
            Assert.False(page.AllGone);
            Assert.Equal("The music folder this track belongs to is gone.", page.Tracks[1].GoneText);
            Assert.Equal("This track’s file is gone.", page.Tracks[3].GoneText);
            await ServerModeViewTests.Pump(() => window.GetVisualDescendants().OfType<Button>().Count(b => b.Classes.Contains("tr")) >= 4, TimeSpan.FromSeconds(5));
            var button = window.GetVisualDescendants().OfType<Button>().First(b => b.DataContext == page.Tracks[1] && b.Classes.Contains("tr"));
            Assert.Equal("The music folder this track belongs to is gone.", ToolTip.GetTip(button));
            Assert.Equal((1, 0.4), (button.Opacity, ((Control)button.Content!).Opacity));

            page.Tracks[1].PlayCommand.Execute(null);
            Assert.Empty(ui.Player.Queue);
            Assert.Equal("The music folder this track belongs to is gone.", ui.Shell.Toast?.Text);
            page.Tracks[2].PlayCommand.Execute(null);
            Assert.Equal([one.Id, two.Id], ui.Player.Queue.Select(q => q.Track.Id));
            Assert.Equal(two.Id, ui.Player.Current?.Track.Id);

            var menu = ui.Shell.MenuFor(page.Tracks[1])!;
            Assert.Equal("Remove from playlist", Assert.Single(menu).Label);
            ui.Shell.PickClick(page.Tracks[0], page.Tracks, ShellViewModel.PickModifier);
            ui.Shell.PickClick(page.Tracks[2], page.Tracks, Avalonia.Input.KeyModifiers.Shift);
            Assert.Equal([one.Id, two.Id], ui.Shell.PickedRows.Select(r => r.Track.Id));

            // Moved over a greyed row: its place counts every row
            api.MovePlaylistTrack(id, Arg.Any<Guid>(), 1, Arg.Any<CancellationToken>()).Returns(List(id, [one, two], [0, 1], Gone(2, "Near Dark"), last));
            page.Move(2, 1);
            await page.Saved;
            await api.Received(1).MovePlaylistTrack(id, Arg.Any<Guid>(), 1, Arg.Any<CancellationToken>());
            Assert.Equal(["One", "Two", "Near Dark", "Alone"], page.Tracks.Select(r => r.Title));
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Older servers left the gap of a deleted row.</summary>
    [AvaloniaFact]
    public async Task GreyedRows_KeepTheirPlace_WhenPositionsHaveGaps()
    {
        var api = Make.Api();
        var id = Guid.NewGuid();
        var list = List(id, [Make.Track("One"), Make.Track("Two"), Make.Track("Three")], [0, 1, 6], Gone(5, "Near Dark"));
        api.Playlist(id, Arg.Any<CancellationToken>()).Returns(list);
        api.FavoriteTracks(Arg.Any<CancellationToken>()).Returns(list);
        api.FavoriteAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        api.FavoriteArtists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ArtistListItemDto>>([]));
        var ui = await ViewShell.Create(api, name: "gone-gaps");
        var (playlist, favourites) = (new PlaylistPageViewModel(ui.Shell, id, "Late night"), new FavouritesPageViewModel(ui.Shell));
        await playlist.Reload();
        await favourites.Reload();
        Assert.Equal(["One", "Two", "Near Dark", "Three"], playlist.Tracks.Select(r => r.Title));
        Assert.Equal(["One", "Two", "Near Dark", "Three"], favourites.Tracks.Select(r => r.Title));
        favourites.Tracks[3].PlayCommand.Execute(null);
        Assert.Equal("Three", ui.Player.Current?.Track.Title);
    }

    [AvaloniaFact]
    public async Task OnlyGreyedRows_PlayIsOff_InAPlaylistAndInFavourites()
    {
        var api = Make.Api();
        var id = Guid.NewGuid();
        api.Playlist(id, Arg.Any<CancellationToken>()).Returns(List(id, [], [], Gone(0, "Near Dark")));
        api.FavoriteTracks(Arg.Any<CancellationToken>()).Returns(List(Guid.NewGuid(), [], [], Gone(0, "Near Dark")));
        api.FavoriteAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        api.FavoriteArtists(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ArtistListItemDto>>([]));
        var ui = await ViewShell.Create(api, name: "all-gone");
        var window = ui.Window();
        try
        {
            var favourites = new FavouritesPageViewModel(ui.Shell);
            foreach (var page in new PageViewModel[] { new PlaylistPageViewModel(ui.Shell, id, "Late night"), favourites })
            {
                ui.Shell.CurrentPage = page;
                await page.Reload();
                Button? Play() => window.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("accent") && b.Classes.Contains("pill") && b.IsEffectivelyVisible);
                await ServerModeViewTests.Pump(() => Play() is not null, TimeSpan.FromSeconds(5));
                Assert.False(Play()!.IsEffectivelyEnabled);
            }
            Assert.False(favourites.TabEmpty);
            Assert.Equal("Remove from favourites", Assert.Single(ui.Shell.MenuFor(favourites.Tracks[0])!).Label);
        }
        finally
        {
            window.Close();
        }
    }
}
