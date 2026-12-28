using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.Headless;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Reordering on the real <c>coral</c> server (#408): a playlist with one track twice, moved on the page; after the
/// page loads again the server's order is the new one. Returns at once without KIRUNA_SERVICE_CORAL_URL.
/// </summary>
[Collection(nameof(Snapshots))]
public class PlaylistReorderLiveTests
{
    [AvaloniaFact]
    public async Task TheNewOrderIsThereAfterAReload()
    {
        if (RealServer.Url is null) return;
        var api = await RealServer.SignIn();
        var album = (await api.Albums(1, 0)).Data[0];
        var tracks = (await api.Album(album.Id)).Tracks.Take(4).Select(t => t.Id).ToList();
        Assert.Equal(4, tracks.Count);
        tracks.Add(tracks[1]); // the same track twice
        var playlist = await api.CreatePlaylist($"Reorder test {Guid.NewGuid():N}", tracks);
        try
        {
            var ui = await ViewShell.Create(api, name: "reorder-live");
            ui.Shell.OpenPlaylist(playlist.Id, playlist.Name);
            await Pump(() => ui.Shell.CurrentPage is PlaylistPageViewModel { IsLoading: false });
            var page = Assert.IsType<PlaylistPageViewModel>(ui.Shell.CurrentPage);
            var before = page.Tracks.Select(t => t.PlaylistTrackId!.Value).ToList();

            page.Tracks[2].PlayCommand.Execute(null);
            page.Move(4, 0); // the second copy to the top
            page.Move(1, 3); // then the first track down
            await page.Saved;
            var expected = new List<Guid>(before);
            var e = expected[4]; expected.RemoveAt(4); expected.Insert(0, e);
            e = expected[1]; expected.RemoveAt(1); expected.Insert(3, e);
            Assert.Equal(expected, page.Tracks.Select(t => t.PlaylistTrackId!.Value));
            // The queue follows, and Next plays the row below the playing one.
            Assert.Equal(expected, ui.Player.Queue.Select(q => q.PlaylistEntry!.Value));
            Assert.Equal(before[2], ui.Player.Current?.PlaylistEntry);
            ui.Player.Next();
            Assert.Equal(expected[expected.IndexOf(before[2]) + 1], ui.Player.Current?.PlaylistEntry);

            await page.Reload();
            await Pump(() => !page.IsLoading);
            Assert.Equal(expected, page.Tracks.Select(t => t.PlaylistTrackId!.Value));
            Assert.Equal(expected, (await api.Playlist(playlist.Id)).Tracks.OrderBy(t => t.Position).Select(t => t.Id));
        }
        finally
        {
            await api.DeletePlaylist(playlist.Id);
        }
    }

    private static async Task Pump(Func<bool> until)
    {
        var end = DateTime.UtcNow + TimeSpan.FromSeconds(20);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
