using System.Security.Cryptography;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// The files a drag takes from a real standalone server over HTTP: the library's bytes and name, again after the tag
/// editor wrote the file with the same size, and after its Undo.
/// </summary>
[Collection(nameof(OnThisComputer))]
public class DragFilesTests(FirstStart first)
{
    [Fact]
    public async Task ADragHasTheLibrarysFileAlsoAfterAnEditThatKeepsTheSize()
    {
        await using var local = Library.NewLocal();
        await using var server = await StandaloneServer.Start(TestFolders.Data);
        await local.Start();
        var api = new CoralApi(server.Address, new Tokens((await local.SignIn()).AccessToken!, null), _ => { }, () => { });
        var folder = TestFolders.New("drags");
        var store = new DownloadStore(() => api, folder, TestFolders.New("drags-list"));

        var album = await api.Album(first.Albums.First(a => a.Name == "Discovery").Id);
        var track = album.Tracks[0];
        var library = Path.Combine((await api.TrackFileInfo(track.Id)).Folder!, (await api.TrackFileInfo(track.Id)).FileName);
        async Task<string> Drag() => Assert.Single(await store.Drags.Get(api, [track], _ => { }, CancellationToken.None));

        var one = await Drag();
        AssertSame(library, one);
        Assert.Equal(one, await Drag());

        // As a download: the plan has the name and the time, and a transcode has neither
        var item = new DownloadItem(DownloadScope.Track, track.Id, track.Title, "Track", [], "original", null, [new DownloadEntry(track)], DateTimeOffset.Now);
        await store.Download(item);
        await AppShell.Until(() => store.Local(track.Id) is not null, "the download");
        Assert.Equal(File.GetLastWriteTimeUtc(library), File.GetLastWriteTimeUtc(store.Local(track.Id)!), TimeSpan.FromSeconds(2));
        Assert.Equal(Path.GetFileName(library), Assert.Single(store.Original(track.Id)!.Planned).FileName);
        var transcode = await api.Sync(DownloadScope.Track, track.Id, "aac:320");
        Assert.True(transcode.Tracks[0].Transcoded);
        Assert.Null(transcode.Tracks[0].FileName);
        Assert.Null(transcode.Tracks[0].FileModifiedAt);
        await api.CancelSync(transcode.Id);

        var size = new FileInfo(library).Length;
        await Task.Delay(TimeSpan.FromSeconds(2.1)); // times closer than this count as one, for exFAT
        var saved = await api.SaveTags([new TrackTagsChangeDto { TrackId = track.Id, Tags = new Dictionary<string, string> { ["title"] = "Another title" } }], SaveTarget.Files);
        Assert.Equal(1, saved.Saved);
        Assert.Equal(size, new FileInfo(library).Length); // the padding took it up
        var two = await Drag();
        Assert.NotEqual(one, two);
        AssertSame(library, two);
        Assert.Equal(two, await Drag());

        await Task.Delay(TimeSpan.FromSeconds(2.1));
        await api.UndoTags();
        AssertSame(library, await Drag());
        store.Close();
    }

    private static void AssertSame(string library, string dragged)
    {
        Assert.Equal(Path.GetFileName(library), Path.GetFileName(dragged));
        Assert.Equal(SHA256.HashData(File.ReadAllBytes(library)), SHA256.HashData(File.ReadAllBytes(dragged)));
    }
}
