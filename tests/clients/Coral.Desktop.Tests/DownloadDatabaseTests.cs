using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Xunit;

namespace Coral.Desktop.Tests;

public sealed class DownloadDatabaseTests : IDisposable
{
    private readonly string _root = Directory.CreateDirectory(Path.Combine(TestTemp.Root, "downloads-db", Guid.NewGuid().ToString("N"))).FullName;
    private string Database => Path.Combine(_root, "downloads.db");
    private string OldList => Path.Combine(_root, "downloads.json");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static DownloadItem Album(string title, int tracks) => new(DownloadScope.Album, Guid.NewGuid(), title, "Album", [Guid.NewGuid()], "original",
        Guid.NewGuid(), Enumerable.Range(1, tracks).Select(n => new DownloadEntry(Make.Track($"{title} {n}"), "flac", n, "Ready")).ToList(), DateTimeOffset.UnixEpoch);

    private static string Json(DownloadIndex index) => JsonSerializer.Serialize(index, CoralApi.Json);
    /// <summary>The file as the next start reads it.</summary>
    private string Reopened() => Json(new DownloadDatabase(Database).Load()!);

    private static DownloadItem Finished(DownloadItem item, int track) =>
        item with { Entries = item.Entries.Select((e, i) => i == track ? e with { Status = DownloadEntry.Downloaded } : e).ToList() };

    [Fact]
    public void AFinishedTrackWritesItsOwnRowOnly()
    {
        var database = new DownloadDatabase(Database);
        var index = new DownloadIndex([Album("Reef", 500), Album("Tide", 500)], []);
        Assert.Equal(1003, database.Save(index));

        index = index with { Items = [index.Items[0], Finished(index.Items[1], 250)] };
        // The track, and the one row with the owner and the folders
        Assert.Equal(2, database.Save(index));
        Assert.Equal(Json(index), Reopened());

        // Also after a start
        database = new DownloadDatabase(Database);
        index = database.Load()!;
        Assert.Equal(2, database.Save(index with { Items = [Finished(index.Items[0], 3), index.Items[1]] }));
    }

    [Fact]
    public void EveryChangeComesBackAtTheNextStart()
    {
        var database = new DownloadDatabase(Database);
        DownloadItem a = Album("A", 3), b = Album("B", 2), c = Album("C", 2);
        foreach (var index in new[]
        {
            new DownloadIndex([a], []),
            new DownloadIndex([c, b, a], ["/music/one.flac", "/music/two.flac"], new DownloadOwner(Guid.NewGuid(), "jp"), "/music", ["/old"]),
            new DownloadIndex([c, a with { Entries = [a.Entries[2]] }], ["/music/two.flac"], new DownloadOwner(null, "jp")),
            new DownloadIndex([b with { Title = "B2" }, c], []),
            new DownloadIndex([], []),
        })
        {
            database.Save(index);
            Assert.Equal(Json(index), Reopened());
        }
    }

    [Fact]
    public void TheListOfAnOlderVersionMovesInOnce()
    {
        var old = new DownloadIndex([Album("Reef", 3)], ["/music/one.flac"], new DownloadOwner(null, "jp"));
        File.WriteAllText(OldList, Json(old));
        Assert.Equal(Json(old), Json(new DownloadFiles(_root).Load()));
        Assert.False(File.Exists(OldList));
        Assert.Equal(Json(old), Json(new DownloadFiles(_root).Load()));
    }

    [Fact]
    public void ADamagedListIsPutAsideAndANewOneCanBeSaved()
    {
        File.WriteAllText(Database, new string('x', 5000));
        var files = new DownloadFiles(_root);
        Assert.Empty(files.Load().Items);
        Assert.True(File.Exists(Path.Combine(_root, "downloads.broken.db")));
        var index = new DownloadIndex([Album("Reef", 3)], []);
        Assert.Null(files.Save(index));
        Assert.Equal(Json(index), Reopened());
    }

    [Fact]
    public void AnOldListThatCantMoveInStays()
    {
        var old = new DownloadIndex([Album("Reef", 3)], []);
        File.WriteAllText(OldList, Json(old));
        Directory.CreateDirectory(Database); // no database can be made here
        Assert.Equal(Json(old), Json(new DownloadFiles(_root).Load()));
        Assert.True(File.Exists(OldList));
    }
}
