using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// The user's Sign out deletes the downloads; after a 401 they stay for the same account, and go for another one. Real
/// files in temporary folders, a fake server.
/// </summary>
[Collection(nameof(Snapshots))]
public class SignOutDownloadsTests : IDisposable
{
    private const string Address = "10.255.255.1:1";
    private static readonly Guid Jp = Guid.NewGuid(), Sam = Guid.NewGuid();

    private readonly string _root = TestTemp.Dir("sign-out-downloads").FullName;
    private readonly Server _server = new();
    private string Music => Path.Combine(_root, "music");
    private string Index => Path.Combine(_root, "downloads.json");

    public SignOutDownloadsTests() => DownloadStore.LocationRetry = TimeSpan.FromMilliseconds(100);

    public void Dispose()
    {
        _server.Holds = false;
        if (!OperatingSystem.IsWindows() && Directory.Exists(Music))
            File.SetUnixFileMode(Music, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    /// <summary>The API and the signed links. Every job has the tracks of its album.</summary>
    private sealed class Server : HttpMessageHandler
    {
        public ConcurrentQueue<string> Asked { get; } = [];
        public Dictionary<Guid, TrackDto[]> Albums { get; } = [];
        /// <summary>The user <c>me</c> answers with; null: every request gets a 401.</summary>
        public Guid? User { get; set; } = Jp;
        public string Container { get; set; } = "flac";
        /// <summary>Files send their first bytes and then nothing more.</summary>
        public volatile bool Holds;
        /// <summary>Set: a new job answers when the test says so.</summary>
        public TaskCompletionSource? JobAnswers { get; set; }
        public TaskCompletionSource? LogoutAnswers { get; set; }
        /// <summary>Runs as the first request comes in.</summary>
        public Action? First { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var path = request.RequestUri!.AbsolutePath;
            var first = First;
            First = null;
            first?.Invoke();
            Asked.Enqueue($"{request.Method} {path}");
            if (path.StartsWith("/files/"))
                return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new Slow(this)) };
            if (User is not { } user) return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            if (path == "/api/Auth/me")
                return Json(new UserDto { Id = user, Username = "jp", Role = UserRole.User, HasPassword = true });
            if (path == "/api/Auth/logout" && LogoutAnswers is { } logout) await logout.Task;
            if (request.Method == HttpMethod.Post && path.StartsWith("/api/downloads/") && Guid.TryParse(path.Split('/')[^1].Split('?')[0], out var album))
            {
                if (JobAnswers is { } job) await job.Task;
                return Json(new SyncJobDto
                {
                    Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Album, ScopeId = album,
                    Delivery = "original", Quality = "original", Status = SyncJobStatus.Ready,
                    Tracks = Albums[album].Select(t => new DownloadTrackDto
                    {
                        Track = t, SearchText = t.Title, Status = DownloadStatus.Ready, Container = Container, Transcoded = false,
                        FileSizeInBytes = 4, Link = $"/files/{t.Id}",
                    }).ToList(),
                });
            }
            return new HttpResponseMessage(request.Method == HttpMethod.Delete || path == "/api/Auth/logout" ? HttpStatusCode.NoContent : HttpStatusCode.NotFound);
        }

        private static HttpResponseMessage Json<T>(T body) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(JsonSerializer.Serialize(body, CoralApi.Json), Encoding.UTF8, "application/json"),
        };

        public int Count(string start) => Asked.Count(a => a.StartsWith(start));

        private sealed class Slow(Server server) : Stream
        {
            private int _left = 4;
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (_left < 4) while (server.Holds) await Task.Delay(5, ct);
                if (_left == 0) return 0;
                buffer.Span[0] = 1;
                _left--;
                return 1;
            }
            public override Task<int> ReadAsync(byte[] b, int o, int c, CancellationToken ct) => ReadAsync(b.AsMemory(o, c), ct).AsTask();
            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();
            public override void Write(byte[] b, int o, int c) => throw new NotSupportedException();
        }
    }

    // MARK: The app

    /// <summary>The app on the test's folders, as after a start.</summary>
    private ShellViewModel App()
    {
        ShellViewModel? shell = null;
        var player = new Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        var store = new DownloadStore(() => shell?.Api, Music, new WatchedFiles(_root) { Saved = index => _saved = index }, _server, TimeProvider.System) { DeleteRetry = TimeSpan.FromMilliseconds(100) };
        shell = new ShellViewModel(player, new SessionStore(_root), null, new PreferencesStore(_root), store) { ApiHandler = _server };
        shell.SignIn.Handler = _server;
        return shell;
    }

    private Task<string?> SignIn(ShellViewModel shell, Guid user, string name, string address = Address)
    {
        _server.User = user;
        return shell.SignedIn(new Uri($"http://{address}/"), address, new LoginResponse
        {
            AccessToken = "access", RefreshToken = "refresh", DeviceId = Guid.NewGuid(),
            User = new UserDto { Id = user, Username = name, Role = UserRole.User, HasPassword = true },
        });
    }

    private Guid NewAlbum(int tracks)
    {
        var id = Guid.NewGuid();
        _server.Albums[id] = Enumerable.Range(1, tracks).Select(n =>
        {
            var t = Make.Track($"T{n}", id);
            return new TrackDto
            {
                Id = t.Id, Title = t.Title, DurationInSeconds = 100, TrackNumber = n, DiscNumber = 1, Artists = t.Artists, Genres = [], Favorited = false, Format = t.Format,
                Album = new SimpleAlbumDto { Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false },
            };
        }).ToArray();
        return id;
    }

    private static Task Download(ShellViewModel shell, Guid album) => shell.Downloads.Download(
        new DownloadItem(DownloadScope.Album, album, "Album", "Album", [album], "original", null, [], DateTimeOffset.Now));

    /// <summary>Signed in as jp with one album of <paramref name="tracks"/> tracks on the disk.</summary>
    private async Task<ShellViewModel> WithDownloads(int tracks = 2)
    {
        var shell = App();
        await SignIn(shell, Jp, "jp");
        var album = NewAlbum(tracks);
        await Download(shell, album);
        await Until(() => shell.Downloads.State(DownloadScope.Album, album) == DownloadState.Downloaded);
        return shell;
    }

    /// <summary>Settings' Sign out, and the yes when it asks.</summary>
    private static async Task SignOut(ShellViewModel shell)
    {
        await shell.SignOutHereCommand.ExecuteAsync(null);
        if (shell.Modal is ConfirmDialog question) await question.ConfirmCommand.ExecuteAsync(null);
        Assert.False(shell.IsSignedIn);
    }

    /// <summary>The server ends the session: a request gets a 401, and so does the refresh.</summary>
    private async Task ServerSignsOut(ShellViewModel shell)
    {
        _server.User = null;
        await Assert.ThrowsAsync<CoralApiException>(() => shell.Api!.Me());
        await Until(() => !shell.IsSignedIn);
    }

    private int Files() => Directory.Exists(Music) ? Directory.GetFiles(Music).Length : 0;

    private static async Task Until(Func<bool> done)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!done())
        {
            if (clock.Elapsed > TimeSpan.FromSeconds(10)) throw new TimeoutException();
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
    }

    /// <summary>Time for something that must not happen.</summary>
    private static async Task Wait(int ms = 300)
    {
        var end = DateTime.UtcNow.AddMilliseconds(ms);
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(10);
        }
    }

    // MARK: The question

    [AvaloniaFact]
    public async Task SignOutAsksWithTheSizeAndCancelChangesNothing()
    {
        var shell = await WithDownloads();
        await shell.SignOutHereCommand.ExecuteAsync(null);
        var question = Assert.IsType<ConfirmDialog>(shell.Modal);
        Assert.Equal("Sign out?", question.Title);
        Assert.Equal($"Signing out also removes 0 KB of downloads from {DownloadFormat.ThisComputer}.", question.Body);
        Assert.Equal("Sign out", question.ConfirmLabel);

        shell.CloseModalCommand.Execute(null);
        await Wait(100);
        Assert.True(shell.IsSignedIn);
        Assert.Equal(2, Files());
        Assert.Single(shell.Downloads.Items);
        Assert.NotNull(new SessionStore(_root).Load());
        Assert.Equal(0, _server.Count("POST /api/Auth/logout"));
    }

    [AvaloniaFact]
    public async Task SignOutWithoutDownloadsDoesntAsk()
    {
        var shell = App();
        await SignIn(shell, Jp, "jp");
        // A first download that has only started doesn't count.
        _server.Holds = true;
        await Download(shell, NewAlbum(2));
        await Until(() => shell.Downloads.Written > 0);

        await shell.SignOutHereCommand.ExecuteAsync(null);
        Assert.Null(shell.Modal);
        Assert.True(shell.ShowsSignIn);
        Assert.Empty(shell.Downloads.Items);
        await Until(() => Files() == 0);
    }

    [AvaloniaFact]
    public async Task TheQuestionClosesWhenTheServerEndsTheSession()
    {
        var shell = await WithDownloads();
        await shell.SignOutHereCommand.ExecuteAsync(null);
        await ServerSignsOut(shell);
        Assert.Null(shell.Modal);
        Assert.Equal(2, Files());
        Assert.Single(shell.Downloads.Items);
    }

    // MARK: Sign out

    [AvaloniaFact]
    public async Task SignOutDeletesFinishedRunningAndWaitingDownloads()
    {
        var shell = await WithDownloads();
        _server.Holds = true;
        await Download(shell, NewAlbum(3));
        await Download(shell, NewAlbum(3));
        await Until(() => shell.Downloads.Written > 0 && shell.Downloads.Items.All(i => i.JobId is not null));
        Assert.Equal(3, Files()); // two and a .part

        await SignOut(shell);
        Assert.Empty(shell.Downloads.Items);
        await Until(() => Files() == 0);
        _server.Holds = false;
        await Wait();
        Assert.Equal(0, Files());
        Assert.True(Directory.Exists(Music));

        var asked = _server.Asked.ToList();
        var logout = asked.FindIndex(a => a == "POST /api/Auth/logout");
        Assert.Equal(3, asked.Take(logout).Count(a => a.StartsWith("DELETE /api/downloads/jobs/")));
        Assert.Empty(App().Downloads.Items);
    }

    [AvaloniaFact]
    public async Task AJobStillBeingMadeIsCancelledBeforeLogout()
    {
        var shell = App();
        await SignIn(shell, Jp, "jp");
        _server.JobAnswers = new TaskCompletionSource();
        await Download(shell, NewAlbum(1));
        await Until(() => _server.Count("POST /api/downloads/") == 1);
        var signingOut = shell.SignOutHereCommand.ExecuteAsync(null);
        await Wait(50);
        Assert.Equal(0, _server.Count("POST /api/Auth/logout"));
        Assert.False(shell.SignOutHereCommand.CanExecute(null));

        _server.JobAnswers.SetResult();
        await signingOut;
        var asked = _server.Asked.ToList();
        var cancelled = asked.FindIndex(a => a.StartsWith("DELETE /api/downloads/jobs/"));
        Assert.InRange(cancelled, 0, asked.FindIndex(a => a == "POST /api/Auth/logout") - 1);
        Assert.Empty(shell.Downloads.Items);
        await Wait(100);
        Assert.Equal(0, _server.Count("GET /files/"));
    }

    /// <summary>Offline nothing goes to the server, and the files still go.</summary>
    [AvaloniaFact]
    public async Task SignOutOfflineDeletesAndSendsNothing()
    {
        var shell = await WithDownloads();
        shell.GoOffline();
        await Wait(50);
        var before = _server.Count("DELETE") + _server.Count("POST");
        await SignOut(shell);
        await Until(() => Files() == 0);
        Assert.Equal(before, _server.Asked.Count(a => a.StartsWith("DELETE") || a.StartsWith("POST")));
    }

    // MARK: What is never deleted

    [AvaloniaFact]
    public async Task OnlyCoralsOwnFilesGo()
    {
        var shell = await WithDownloads();
        var mine = Path.Combine(Music, "My song.flac");
        var unknown = Path.Combine(Music, $"{Guid.NewGuid()}.flac");
        var next = Path.Combine(_root, "beside.flac");
        var folder = Directory.CreateDirectory(Path.Combine(_root, "library")).FullName;
        var linkedFile = Path.Combine(folder, "song.flac");
        foreach (var f in new[] { mine, unknown, next, linkedFile }) File.WriteAllText(f, "mine");
        // A download that is a link now, to a file outside; and a linked folder.
        var track = shell.Downloads.LocalTracks().First();
        var link = shell.Downloads.Local(track.Id)!;
        // Links on Windows need a right that a normal account doesn't have.
        if (!OperatingSystem.IsWindows())
        {
            Directory.CreateSymbolicLink(Path.Combine(Music, "linked"), folder);
            File.Delete(link);
            File.CreateSymbolicLink(link, linkedFile);
        }

        await SignOut(shell);
        await Until(() => !File.Exists(Path.Combine(Music, $"{_server.Albums.Values.Single()[1].Id}.flac")));
        await Until(() => DeletingInIndex() == 0);
        Assert.All(new[] { mine, unknown, next, linkedFile }, f => Assert.Equal("mine", File.ReadAllText(f)));
        if (OperatingSystem.IsWindows()) return;
        Assert.True(Directory.Exists(Path.Combine(Music, "linked")));
        Assert.Equal(linkedFile, new FileInfo(link).LinkTarget);
    }

    /// <summary>The user keeps downloads on a larger disk through a link: Coral's files there go, the rest stays.</summary>
    [AvaloniaFact]
    public async Task ALinkedDownloadFolderKeepsTheUsersFiles()
    {
        if (OperatingSystem.IsWindows()) return;
        var disk = Directory.CreateDirectory(Path.Combine(_root, "disk")).FullName;
        Directory.CreateSymbolicLink(Music, disk);
        File.WriteAllText(Path.Combine(disk, "My song.flac"), "mine");
        var shell = await WithDownloads();
        Assert.Equal(3, Directory.GetFiles(disk).Length);
        await SignOut(shell);
        await Until(() => Directory.GetFiles(disk).Length == 1);
        Assert.True(Directory.Exists(Music));
        Assert.True(File.Exists(Path.Combine(disk, "My song.flac")));
    }

    /// <summary>The server's file type is part of the path: one that leads out of the folder downloads and deletes nothing.</summary>
    [AvaloniaFact]
    public async Task ABadFileTypeNeverLeavesTheFolder()
    {
        _server.Container = "x/../../outside";
        var outside = Path.Combine(_root, "outside");
        File.WriteAllText(outside, "mine");
        var shell = App();
        await SignIn(shell, Jp, "jp");
        await Download(shell, NewAlbum(1));
        await Until(() => shell.Downloads.Items.Any(i => i.Entries.Any(e => e.Error is not null)));
        await SignOut(shell);
        await Wait(100);
        Assert.Equal(0, _server.Count("GET /files/"));
        Assert.Equal("mine", File.ReadAllText(outside));
    }

    /// <summary>Only names Coral gives are deleted, whatever the saved list says.</summary>
    [Theory]
    [InlineData("My song.flac")]
    [InlineData("0b0e5a52-7a40-4c2a-8a1f-0d6c4b1f2e3d")]
    [InlineData("0b0e5a52-7a40-4c2a-8a1f-0d6c4b1f2e3d.flac.bak")]
    public void OtherNamesAreLeftAlone(string name)
    {
        var file = Path.Combine(_root, name);
        File.WriteAllText(file, "mine");
        Assert.Null(DownloadFiles.Delete(file));
        Assert.True(File.Exists(file));
    }

    // MARK: Closing Coral, and files that can't be deleted

    [AvaloniaFact]
    public async Task ClosingCoralDuringTheDeleteGoesOnAtTheNextStart()
    {
        var shell = await WithDownloads(tracks: 4);
        // The first two files go, then Coral "closes": the delete never comes back.
        using var closed = new ManualResetEventSlim();
        var deleted = 0;
        shell.Downloads.DeleteFile = f =>
        {
            if (Interlocked.Increment(ref deleted) > 2) closed.Wait();
            return DownloadFiles.Delete(f);
        };
        try
        {
            await SignOut(shell);
            await Until(() => Files() == 2);

            var next = App();
            Assert.Empty(next.Downloads.Items);
            Assert.Equal(0, next.Downloads.BytesOnDisk);
            await Until(() => Files() == 0 && DeletingInIndex() == 0);
        }
        finally
        {
            closed.Set();
        }
    }

    /// <summary>Closed while Sign out waits for the server: signed out, and the downloads go.</summary>
    [AvaloniaFact]
    public async Task ClosingCoralDuringTheWaitForTheServerSignsOut()
    {
        var shell = await WithDownloads();
        shell.Downloads.DeleteFile = _ => "closed";
        _server.LogoutAnswers = new TaskCompletionSource();
        await shell.SignOutHereCommand.ExecuteAsync(null);
        var signingOut = Assert.IsType<ConfirmDialog>(shell.Modal).ConfirmCommand.ExecuteAsync(null);
        await Until(() => new SessionStore(_root).Load() is null);
        Assert.True(shell.IsSignedIn);
        Assert.Null(new SessionStore(_root).Load());

        var next = App();
        Assert.Empty(next.Downloads.Items);
        await Until(() => Files() == 0);
        _server.LogoutAnswers.SetResult();
        await signingOut;
    }

    [AvaloniaFact]
    public async Task AFileThatCantBeDeletedGoesLater()
    {
        var shell = await WithDownloads(tracks: 3);
        var stuck = shell.Downloads.Local(shell.Downloads.LocalTracks().First().Id)!;
        var locked = true;
        shell.Downloads.DeleteFile = f => f == stuck && Volatile.Read(ref locked) ? "in use" : DownloadFiles.Delete(f);
        await SignOut(shell);
        await Until(() => Files() == 1 && DeletingInIndex() == 1);
        Assert.Equal(0, shell.Downloads.BytesOnDisk);

        Volatile.Write(ref locked, false);
        await Until(() => Files() == 0 && DeletingInIndex() == 0);
    }

    /// <summary>A real refusal: a folder without the right to delete. The files go once Coral may.</summary>
    [AvaloniaFact]
    public async Task AReadOnlyFolderIsTriedAgain()
    {
        if (OperatingSystem.IsWindows() || Environment.UserName == "root") return;
        var shell = await WithDownloads();
        File.SetUnixFileMode(Music, UnixFileMode.UserRead | UnixFileMode.UserExecute);
        await SignOut(shell);
        await Wait();
        Assert.Equal(2, Files());
        Assert.Empty(shell.Downloads.Items);
        File.SetUnixFileMode(Music, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        await Until(() => Files() == 0);
    }

    /// <summary>Windows refuses to delete an open file (the playing one). CI runs on Linux only: run this on a PC.</summary>
    [AvaloniaFact]
    public async Task AnOpenFileOnWindowsGoesOnceItIsClosed()
    {
        if (!OperatingSystem.IsWindows()) return;
        var shell = await WithDownloads();
        var file = shell.Downloads.Local(shell.Downloads.LocalTracks().First().Id)!;
        using (File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await SignOut(shell);
            await Until(() => Files() == 1);
            await Wait();
            Assert.True(File.Exists(file));
        }
        await Until(() => Files() == 0);
    }

    [AvaloniaFact]
    public async Task ADriveThatIsAwayIsEmptiedWhenItIsBack()
    {
        var shell = await WithDownloads();
        Directory.Move(Music, Music + ".away");
        await shell.SignOutHereCommand.ExecuteAsync(null);
        Assert.IsType<ConfirmDialog>(shell.Modal); // the saved sizes count
        await SignOut(shell);
        Assert.Empty(shell.Downloads.LocalTracks());
        await Wait();
        Assert.Equal(2, DeletingInIndex());
        Directory.Move(Music + ".away", Music);
        await Until(() => Files() == 0 && DeletingInIndex() == 0);
    }

    /// <summary>The next user downloads the same track while the last user's file is still in use.</summary>
    [AvaloniaFact]
    public async Task ANewDownloadOfTheSameTrackWaitsForTheOldFile()
    {
        var shell = await WithDownloads(tracks: 1);
        var album = _server.Albums.Keys.Single();
        var locked = true;
        shell.Downloads.DeleteFile = f => Volatile.Read(ref locked) ? "in use" : DownloadFiles.Delete(f);
        await SignOut(shell);
        await SignIn(shell, Sam, "sam");
        await Download(shell, album);
        await Until(() => shell.Downloads.Items.Single().JobId is not null);
        await Wait();
        Assert.Equal(DownloadState.Downloading, shell.Downloads.State(DownloadScope.Album, album));
        Assert.Equal(1, _server.Count("GET /files/"));

        Volatile.Write(ref locked, false);
        await Until(() => shell.Downloads.State(DownloadScope.Album, album) == DownloadState.Downloaded);
        await Wait();
        Assert.Equal(2, _server.Count("GET /files/"));
        Assert.Equal(1, Files());
    }

    /// <summary>Location › Change… puts a new file where an old one still has to go: no later try, and no restart, deletes it.</summary>
    [AvaloniaFact]
    public async Task AMovedFileIsNotTakenForTheOldOne()
    {
        var shell = await WithDownloads(tracks: 1);
        var store = shell.Downloads;
        var album = _server.Albums.Keys.Single();
        store.DeleteFile = _ => "in use";
        await store.RemoveAll();
        Assert.Null(store.MoveTo(Path.Combine(_root, "elsewhere")));
        await Download(shell, album);
        await Until(() => store.State(DownloadScope.Album, album) == DownloadState.Downloaded);
        Assert.Equal(1, DeletingInIndex()); // the old file in the first folder

        // Between two tries: a file that is being deleted as the folder moves downloads again. A try ends with a new version.
        var version = store.Version;
        await Until(() => store.Version != version);
        Assert.Null(store.MoveTo(Music));
        Assert.Equal(0, DeletingInIndex());
        store.DeleteFile = DownloadFiles.Delete;
        await Wait();
        Assert.Equal(DownloadState.Downloaded, store.State(DownloadScope.Album, album));
        var next = App();
        await Wait();
        Assert.Equal(DownloadState.Downloaded, next.Downloads.State(DownloadScope.Album, album));
        Assert.Equal(1, Files());
    }

    // MARK: A full disk

    /// <summary>downloads.json can't be written: the file it is written to first has no space, or has one again.</summary>
    private void DiskIsFull(bool full)
    {
        if (full) File.CreateSymbolicLink(Index + ".tmp", "/dev/full");
        else File.Delete(Index + ".tmp");
    }

    [AvaloniaFact]
    public async Task AFullDiskKeepsEverythingAndSaysSo()
    {
        if (!OperatingSystem.IsLinux()) return; // /dev/full
        var shell = await WithDownloads();
        await shell.SignOutHereCommand.ExecuteAsync(null);
        var question = Assert.IsType<ConfirmDialog>(shell.Modal);
        DiskIsFull(true);
        await question.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("This computer is out of space.", question.Error);
        Assert.Same(question, shell.Modal);
        await Wait();
        Assert.True(shell.IsSignedIn);
        Assert.NotNull(new SessionStore(_root).Load());
        Assert.Equal(2, shell.Downloads.LocalTracks().Count());
        Assert.Equal(2, Files());
        Assert.Equal(0, _server.Count("DELETE") + _server.Count("POST /api/Auth/logout"));

        DiskIsFull(false);
        await question.ConfirmCommand.ExecuteAsync(null);
        Assert.False(shell.IsSignedIn);
        await Until(() => Files() == 0);
    }

    /// <summary>Another account can't sign in while the last one's downloads can't go: it would see them.</summary>
    [AvaloniaFact]
    public async Task AFullDiskKeepsAnotherAccountOut()
    {
        if (!OperatingSystem.IsLinux()) return;
        var shell = await WithDownloads();
        await ServerSignsOut(shell);
        DiskIsFull(true);
        Assert.Equal("This computer is out of space.", await SignIn(shell, Sam, "sam"));
        Assert.False(shell.IsSignedIn);
        Assert.Null(new SessionStore(_root).Load());
        Assert.Equal(2, Files());

        Assert.Null(await SignIn(shell, Jp, "jp"));
        Assert.Equal(2, shell.Downloads.LocalTracks().Count());
    }

    /// <summary>The old file is gone, and the saved list still names it: a new download waits, so no restart deletes it.</summary>
    [AvaloniaFact]
    public async Task ANewDownloadWaitsUntilTheListIsSaved()
    {
        if (!OperatingSystem.IsLinux()) return;
        var shell = await WithDownloads(tracks: 1);
        var album = _server.Albums.Keys.Single();
        var locked = true;
        shell.Downloads.DeleteFile = f => Volatile.Read(ref locked) ? "in use" : DownloadFiles.Delete(f);
        await SignOut(shell);
        await SignIn(shell, Sam, "sam");
        await Download(shell, album);
        await Until(() => shell.Downloads.Items.Single().JobId is not null);
        DiskIsFull(true);
        Volatile.Write(ref locked, false);
        await Until(() => Files() == 0);
        await Wait();
        Assert.Equal(0, Files());
        DiskIsFull(false);
        await Until(() => shell.Downloads.State(DownloadScope.Album, album) == DownloadState.Downloaded);
        Assert.Equal(0, DeletingInIndex());
    }

    /// <summary>Remove download of a file in use: Sign out still knows about it.</summary>
    [AvaloniaFact]
    public async Task ARemovedFileInUseGoesLater()
    {
        var shell = await WithDownloads(tracks: 1);
        var locked = true;
        shell.Downloads.DeleteFile = f => Volatile.Read(ref locked) ? "in use" : DownloadFiles.Delete(f);
        await shell.Downloads.RemoveAll();
        Assert.Empty(shell.Downloads.Items);
        Assert.Equal(1, DeletingInIndex());
        Volatile.Write(ref locked, false);
        await Until(() => Files() == 0);
    }

    /// <summary>Removed as its last bytes arrive: the file doesn't stay behind without a download that lists it.</summary>
    [AvaloniaFact]
    public async Task ADownloadRemovedWhileItRunsLeavesNoFile()
    {
        var shell = App();
        await SignIn(shell, Jp, "jp");
        _server.Holds = true;
        await Download(shell, NewAlbum(1));
        await Until(() => shell.Downloads.Written > 0);
        await shell.Downloads.RemoveAll();
        _server.Holds = false;
        await Until(() => shell.Downloads.Fetching is null);
        await Wait(100);
        Assert.Equal(0, Files());
    }

    /// <summary>The same download started again while a track arrives keeps that track.</summary>
    [AvaloniaFact]
    public async Task ADownloadStartedAgainKeepsTheArrivingTrack()
    {
        var shell = App();
        await SignIn(shell, Jp, "jp");
        var album = NewAlbum(1);
        _server.Holds = true;
        await Download(shell, album);
        await Until(() => shell.Downloads.Written > 0);
        _server.JobAnswers = new TaskCompletionSource();
        await shell.Downloads.Download(shell.Downloads.Items.Single() with
        {
            JobId = null, Entries = shell.Downloads.Items.Single().Entries.Select(e => new DownloadEntry(e.Track)).ToList(),
        });
        _server.Holds = false;
        await Until(() => shell.Downloads.Fetching is null);
        _server.JobAnswers.SetResult();
        await Until(() => shell.Downloads.State(DownloadScope.Album, album) == DownloadState.Downloaded);
        Assert.Equal(1, _server.Count("GET /files/"));
    }

    // MARK: The server ends the session

    [AvaloniaTheory]
    [InlineData(Address)]
    [InlineData("10.255.255.2:1")]
    public async Task TheSameAccountFindsItsDownloadsAfterA401(string address)
    {
        var shell = await WithDownloads();
        _server.Holds = true;
        var running = NewAlbum(3);
        await Download(shell, running);
        await Until(() => shell.Downloads.Written > 0);
        await ServerSignsOut(shell);
        Assert.Equal(2, shell.Downloads.Items.Count);

        // The running track finishes; the rest waits, and the window goes on (it froze here).
        _server.Holds = false;
        await Until(() => shell.Downloads.Fetching is null);
        await Wait();
        Assert.Equal(3, Files());

        await SignIn(shell, Jp, "jp", address);
        Assert.Equal(2, shell.Downloads.Items.Count);
        await Until(() => shell.Downloads.State(DownloadScope.Album, running) == DownloadState.Downloaded);
        Assert.Equal(5, Files());
    }

    [AvaloniaFact]
    public async Task AnotherAccountNeverSeesThemAfterA401()
    {
        var shell = await WithDownloads();
        _server.Holds = true;
        await Download(shell, NewAlbum(3));
        await Until(() => shell.Downloads.Written > 0);
        await ServerSignsOut(shell);
        var seen = -1;
        shell.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShellViewModel.Api) && shell.IsSignedIn) seen = shell.Downloads.Items.Count;
        };
        await SignIn(shell, Sam, "sam");
        Assert.Equal(0, seen);
        Assert.Empty(shell.Downloads.LocalTracks());
        await Until(() => Files() == 0);
        Assert.Equal(new DownloadOwner(Sam, "sam"), shell.Downloads.Owner);
    }

    /// <summary>"Use this computer" opens while a server's downloads wait: nothing about them goes to the library here.</summary>
    [AvaloniaFact]
    public async Task TheLibraryOnThisComputerGetsNoDownloadWork()
    {
        var shell = await WithDownloads();
        _server.Holds = true;
        await Download(shell, NewAlbum(3));
        await Until(() => shell.Downloads.Written > 0);
        await ServerSignsOut(shell);
        _server.Holds = false;
        await Until(() => shell.Downloads.Fetching is null);

        _server.User = Jp;
        shell.Api = new CoralApi(ThisComputer.Base, new Tokens("access", null), _ => { }, () => { }, handler: _server);
        var before = _server.Asked.Count(a => a.Contains("/files/") || a.Contains("/downloads/"));
        await shell.Downloads.Resume();
        await Wait();
        Assert.Equal(before, _server.Asked.Count(a => a.Contains("/files/") || a.Contains("/downloads/")));
        Assert.Equal(2, shell.Downloads.Items.Count);
        Assert.Equal(3, Files());
    }

    // MARK: Whose downloads: an app updated from a version that saved no owner

    /// <summary>What an older version leaves: the same list without an owner.</summary>
    private void ForgetOwner() =>
        File.WriteAllText(Index, JsonSerializer.Serialize(JsonSerializer.Deserialize<DownloadIndex>(File.ReadAllText(Index), CoralApi.Json)! with { Owner = null, Deleting = null }, CoralApi.Json));

    private volatile DownloadIndex? _saved;
    /// <summary>How many files downloads.json, as an app last saved it, still has to delete.</summary>
    private int DeletingInIndex() => _saved!.Deleting!.Count;

    [AvaloniaFact]
    public async Task ASavedSessionBecomesTheOwner()
    {
        await WithDownloads();
        ForgetOwner();
        DownloadOwner? saved = null;
        _server.First = () => saved = JsonSerializer.Deserialize<DownloadIndex>(File.ReadAllText(Index), CoralApi.Json)!.Owner;
        var shell = App();
        await shell.Start();
        await Until(() => saved is not null);
        Assert.Equal(new DownloadOwner(null, "jp"), saved); // before the first request
        await Until(() => shell.Downloads.Owner!.Id == Jp);
        Assert.Single(shell.Downloads.Items);
    }

    [AvaloniaTheory]
    [InlineData("jp", 1)]
    [InlineData("sam", 0)]
    public async Task WithOnlyANameTheNamesAreCompared(string name, int left)
    {
        await WithDownloads();
        ForgetOwner();
        _server.User = null; // the session ended before the server said who it was
        var shell = App();
        await shell.Start();
        await Until(() => !shell.IsSignedIn);
        Assert.Equal(new DownloadOwner(null, "jp"), shell.Downloads.Owner);
        await SignIn(shell, name == "jp" ? Jp : Sam, name);
        Assert.Equal(left, shell.Downloads.Items.Count);
        await Until(() => Files() == left * 2);
    }

    [AvaloniaFact]
    public async Task WithNoOwnerAtAllTheyStay()
    {
        await WithDownloads();
        ForgetOwner();
        new SessionStore(_root).Save(null);
        var shell = App();
        await shell.Start();
        Assert.Null(shell.Downloads.Owner);
        await SignIn(shell, Sam, "sam");
        Assert.Single(shell.Downloads.Items);
        Assert.Equal(new DownloadOwner(Sam, "sam"), shell.Downloads.Owner);
        await Wait(100);
        Assert.Equal(2, Files());
    }
}
