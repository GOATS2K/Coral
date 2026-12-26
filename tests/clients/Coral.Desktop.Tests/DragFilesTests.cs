using System.Net;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The files another app gets from a server on another computer: real files on the disk, a pretend server.</summary>
[Collection(nameof(Snapshots))]
public sealed class DragFilesTests : IDisposable
{
    private readonly string _root = TestTemp.Dir("drag-files").FullName;
    private readonly ICoralApi _api = Make.Api();
    private readonly RemoteFiles _server;
    private readonly FullDisk _disk;
    private readonly DownloadStore _store;
    private readonly SimpleTrackDto _track = Make.Track("Archangel", artist: "Burial");
    private string Music => Path.Combine(_root, "music");
    private string Album => Path.Combine(Music, "Burial - Album");

    public DragFilesTests()
    {
        _server = new RemoteFiles(_api);
        _disk = new FullDisk(Path.Combine(_root, "index"));
        _store = new DownloadStore(() => _api, Music, _disk, _server, TimeProvider.System);
        _server.Put(_track, "02 - Archangel.flac", "original");
    }

    public void Dispose() => _store.Close();

    private Task<IReadOnlyList<string>> Get(params SimpleTrackDto[] tracks) => _store.Drags.Get(_api, tracks, _ => { }, CancellationToken.None);
    private async Task<string> File1() => Assert.Single(await Get(_track));
    private static string Text(string path) => File.ReadAllText(path);
    private string[] OnDisk() => Directory.Exists(Music) ? Directory.GetFiles(Music, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(Music, f)).Order().ToArray() : [];

    private static async Task Until(Func<bool> done)
    {
        for (var clock = System.Diagnostics.Stopwatch.StartNew(); !done();)
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException();
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
    }

    /// <summary>Downloads the track, as the Download menu does.</summary>
    private async Task Download(string quality = "original", bool named = true, DownloadScope scope = DownloadScope.Track)
    {
        var info = await _api.TrackFileInfo(_track.Id);
        _api.Sync(scope, _track.Id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new SyncJobDto
        {
            Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = Enum.Parse<SyncJobScope>(scope.ToString()), ScopeId = _track.Id, Delivery = "original", Quality = quality, Status = SyncJobStatus.Ready,
            Tracks = [new DownloadTrackDto
            {
                Track = new TrackDto
                {
                    Id = _track.Id, Title = _track.Title, DurationInSeconds = 1, TrackNumber = 1, DiscNumber = 1, Artists = _track.Artists, Genres = [], Favorited = false, Format = _track.Format,
                    Album = new SimpleAlbumDto { Id = _track.Album.Id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false },
                },
                SearchText = "", Status = DownloadStatus.Ready, Container = "flac", Transcoded = false, FileSizeInBytes = info.SizeInBytes, Link = $"/files/{_track.Id}",
                FileName = named ? info.FileName : null, FileModifiedAt = named ? info.ModifiedAt : null,
            }],
        });
        await _store.Download(new DownloadItem(scope, _track.Id, "Archangel", "Track", [], quality, null, [new DownloadEntry(_track)], DateTimeOffset.Now));
        await Until(() => _store.State(scope, _track.Id) == DownloadState.Downloaded);
        _server.Fetched.Clear();
    }

    [AvaloniaFact]
    public async Task TheOriginalComesWithItsNameItsBytesAndTheServersTimeAndIsUsedAgain()
    {
        List<double> told = [];
        var path = Assert.Single(await _store.Drags.Get(_api, [_track], told.Add, CancellationToken.None));
        Assert.Equal(Path.Combine(Album, "02 - Archangel.flac"), path);
        Assert.Equal("original", Text(path));
        Assert.Equal(RemoteFiles.At.UtcDateTime, File.GetLastWriteTimeUtc(path));
        await _api.Received(1).Stream(_track.Id, "original", "original", Arg.Any<CancellationToken>());
        await Until(() => told.Contains(1));

        Assert.Equal(path, await File1());
        Assert.Single(_server.Fetched);
        Assert.Single(OnDisk());
        Assert.Empty(_store.Items); // no download
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AnEditThatKeepsTheSizeGivesTheNewFileAndTheOldOneStays(bool downloaded)
    {
        if (downloaded) await Download();
        var old = await File1();
        _server.Put(_track, "02 - Archangel.flac", "ORIGINAL", RemoteFiles.At.AddMinutes(1));
        _server.Fetched.Clear();

        var fresh = await File1();
        Assert.Equal(Path.Combine(Album + " (2)", "02 - Archangel.flac"), fresh);
        Assert.Equal("ORIGINAL", Text(fresh));
        Assert.Equal("original", Text(old));
        Assert.Single(_server.Fetched);
        Assert.Equal(fresh, await File1());
        Assert.Single(_server.Fetched);
    }

    [AvaloniaFact]
    public async Task AnEditDuringTheFetchIsSeenAtTheNextDrag()
    {
        _server.BeforeBytes = () => _server.Put(_track, "02 - Archangel.flac", "ORIGINAL", RemoteFiles.At.AddMinutes(1));
        await File1();
        _server.BeforeBytes = null;
        var next = await File1();
        Assert.Equal(2, _server.Fetched.Count);
        Assert.Equal("ORIGINAL", Text(next));
        Assert.Equal(RemoteFiles.At.AddMinutes(1).UtcDateTime, File.GetLastWriteTimeUtc(next));
    }

    [AvaloniaFact]
    public async Task AFileAnotherAppChangedOrAServerWithoutTimesIsFetchedAgain()
    {
        var path = await File1();
        File.WriteAllText(path, "ORIGINAL");
        Assert.Equal("original", Text(await File1()));
        Assert.Equal("ORIGINAL", Text(path));

        _server.Put(_track, "02 - Archangel.flac", "original", null);
        await File1();
        Assert.Equal(3, _server.Fetched.Count);
    }

    [AvaloniaFact]
    public async Task ADownloadIsCopiedWithNoFetchAlsoOffline()
    {
        await Download();
        var path = await File1();
        Assert.Equal("original", Text(path));
        Assert.Equal("02 - Archangel.flac", Path.GetFileName(path));
        File.Delete(path);
        _server.Away = true;
        Assert.Equal(path, await File1());
        Assert.Equal(path, await File1());
        Assert.Empty(_server.Fetched);

        // Remove all takes the download, never the dragged file
        await _store.RemoveAll();
        Assert.Equal(["Burial - Album/02 - Archangel.flac".Replace('/', Path.DirectorySeparatorChar)], OnDisk());
    }

    [AvaloniaTheory]
    [InlineData("aac:320", true)] // converted
    [InlineData("original", false)] // from before Coral kept the name and the time
    public async Task ADownloadThatCouldBeAnotherFileIsNeverGiven(string quality, bool named)
    {
        await Download(quality, named);
        Assert.Equal("original", Text(await File1()));
        Assert.Single(_server.Fetched);
        Directory.Delete(Album, recursive: true);
        _server.Away = true;
        Assert.True((await Assert.ThrowsAsync<CoralApiException>(File1)).Unreachable);
    }

    /// <summary>Both are named after the track, as an ALAC file and its AAC copy are (.m4a): the second download finds the first one's file.</summary>
    [AvaloniaFact]
    public async Task AConvertedFileThatARemovedDownloadLeftIsNeverGiven()
    {
        _server.Put(_track, "02 - Archangel.flac", "aac copy"); // as long as the original
        await Download("aac:320", named: false, DownloadScope.Playlist);
        _server.Put(_track, "02 - Archangel.flac", "original");
        await Download(scope: DownloadScope.Album);
        await _store.Remove(DownloadItem.KeyOf(DownloadScope.Playlist, _track.Id));
        Assert.Equal("aac copy", Text(_store.Local(_track.Id)!));
        Assert.NotNull(_store.Original(_track.Id));

        _server.Away = true;
        Assert.True((await Assert.ThrowsAsync<CoralApiException>(File1)).Unreachable);
        _server.Away = false;
        Assert.Equal("original", Text(await File1()));
    }

    [AvaloniaFact]
    public async Task ServerAwayAndNoDownload()
    {
        _server.Away = true;
        Assert.True((await Assert.ThrowsAsync<CoralApiException>(File1)).Unreachable);
        Assert.Empty(OnDisk());
    }

    [AvaloniaFact]
    public async Task AConnectionThatEndsEarlyLeavesNothing()
    {
        _server.Cut = true;
        Assert.Equal("The download stopped. Try again.", (await Assert.ThrowsAsync<DragFilesException>(File1)).Message);
        Assert.Empty(OnDisk());
        Assert.False(Directory.Exists(Album));
        _server.Cut = false;
        Assert.Equal("original", Text(await File1()));
    }

    /// <summary>An older server sends no time. Only its error answer means that a file is gone.</summary>
    [AvaloniaFact]
    public async Task ACutConnectionToAnOlderServerStopsTheDrag()
    {
        var second = Make.Track("Second", artist: "Burial");
        _server.Put(_track, "02 - Archangel.flac", "original", null);
        _server.Put(second, "03 - Second.flac", "second", null);
        _server.Cut = true;
        Assert.Equal("The download stopped. Try again.", (await Assert.ThrowsAsync<DragFilesException>(() => Get(_track, second))).Message);
        Assert.Equal([_track.Id], _server.Fetched);
        Assert.Empty(OnDisk());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFullDiskLeavesNothing(bool downloaded)
    {
        if (downloaded) await Download();
        var before = OnDisk();
        _disk.Full = true;
        Assert.Equal("This computer is out of space.", (await Assert.ThrowsAsync<DragFilesException>(File1)).Message);
        Assert.Equal(before, OnDisk());
        Assert.False(Directory.Exists(Album));
    }

    [AvaloniaFact]
    public async Task ADownloadFolderThatIsGoneIsNotMadeAgain()
    {
        await Download();
        Directory.Move(Music, Music + "-away");
        _server.Put(_track, "02 - Archangel.flac", "edited since");
        Assert.Equal("Coral can’t save to the download folder.", (await Assert.ThrowsAsync<DragFilesException>(File1)).Message);
        Assert.False(Directory.Exists(Music));
    }

    [AvaloniaFact]
    public async Task ATrackTheServerNoLongerHasIsLeftOutAndTheOrderStays()
    {
        var (gone, second, lost) = (Make.Track("Gone"), Make.Track("Second", artist: "Burial"), Make.Track("Lost"));
        _api.TrackFileInfo(gone.Id, Arg.Any<CancellationToken>()).Returns<TrackFileInfoDto>(_ => throw new CoralApiException(new ApiError { Error = "x" }, HttpStatusCode.NotFound));
        _server.Put(second, "01 - Second.flac", "second");
        Assert.Equal(["01 - Second.flac", "02 - Archangel.flac"], (await Get(second, gone, _track, second)).Select(Path.GetFileName));

        // Known to the server, and its file is gone from the disk there
        _server.Put(lost, "03 - Lost.flac", "", null);
        _server.Status = HttpStatusCode.InternalServerError;
        Assert.Empty(await Get(lost));
    }

    [AvaloniaFact]
    public async Task TwoTracksWithOneNameBothComeWithIt()
    {
        var other = Make.Track("Intro", artist: "Burial");
        _server.Put(other, "02 - Archangel.flac", "the one on disc two");
        var files = await Get(_track, other);
        Assert.Equal(["original", "the one on disc two"], files.Select(Text));
        Assert.All(files, f => Assert.Equal("02 - Archangel.flac", Path.GetFileName(f)));
    }

    [AvaloniaFact]
    public async Task OneFetchForTwoDragsAndItStopsWithTheLast()
    {
        _server.Hold = new();
        using CancellationTokenSource first = new(), second = new();
        var a = _store.Drags.Get(_api, [_track], _ => { }, first.Token);
        await Until(() => _server.Fetched.Count == 1);
        var b = _store.Drags.Get(_api, [_track], _ => { }, second.Token);
        await Until(() => OnDisk().Length == 1);
        Assert.EndsWith(".part", OnDisk()[0]);
        first.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => a);
        Assert.Single(OnDisk());
        second.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => b);

        // A new drag at once waits for the half file to go
        _server.Hold = RemoteFiles.Released();
        Assert.Equal("original", Text(await File1()));
        Assert.Equal(2, _server.Fetched.Count);
        Assert.Single(OnDisk());
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SignOutAndClosingCoralDeleteTheHalfFile(bool closing)
    {
        _server.Hold = new();
        var drag = File1();
        await Until(() => OnDisk().Length == 1);
        if (closing)
        {
            _store.Close();
            Assert.Empty(OnDisk()); // before Coral is gone
        }
        else _store.Drags.Stop();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => drag);
        Assert.Empty(OnDisk());
    }

    [Theory]
    [InlineData("01 - AC\\DC?.flac", "01 - AC_DC_.flac", "01 - AC\\DC?.flac")]
    [InlineData("../../.ssh/config", "config", "config")]
    [InlineData("..", "._", "_")]
    [InlineData("CON.flac", "_CON.flac", "CON.flac")]
    [InlineData("a: b.flac ", "a_ b.flac_", "a: b.flac ")]
    [InlineData("", "_", "_")]
    [InlineData("東京 #1 100%.flac", "東京 #1 100%.flac", "東京 #1 100%.flac")]
    public void NamesThisComputerCanStore(string name, string windows, string other)
    {
        Assert.Equal(windows, DragFiles.LocalName(name, windows: true));
        Assert.Equal(other, DragFiles.LocalName(name, windows: false));
    }
}
