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
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The disk as the worker uses it, with a log of each call and the thread it came on.</summary>
internal sealed class WatchedFiles(string directory) : DownloadFiles(directory)
{
    public ConcurrentQueue<string> Calls { get; } = [];
    public ConcurrentQueue<int> Threads { get; } = [];
    /// <summary>Runs before each call, on its thread: a test holds the call here.</summary>
    public Action<string>? Before { get; set; }

    /// <summary>
    /// Told of each list the app has saved. Tests read the list from here: Windows doesn't let them read downloads.json
    /// while the app writes it.
    /// </summary>
    public Action<DownloadIndex>? Saved { get; init; }

    private void Note(string call)
    {
        Before?.Invoke(call);
        Calls.Enqueue(call);
        Threads.Enqueue(Environment.CurrentManagedThreadId);
    }

    public override string? Save(DownloadIndex index)
    {
        Note("save");
        if (base.Save(index) is { } problem) return problem;
        Saved?.Invoke(index);
        return null;
    }
    public override HashSet<string>? Names(string folder) { Note("names"); return base.Names(folder); }
    public override string? Unwritable(string folder, bool create = true) { Note("check"); return base.Unwritable(folder, create); }
    public override DriveSpace? Space(string folder) { Note("space"); return base.Space(folder); }
    public override long Length(string path) { Note("length"); return base.Length(path); }
    public override Stream Create(string part) { Note("create"); return base.Create(part); }
    public override void Move(string from, string to) { Note(from == DownloadList.PartOf(to) ? "land" : "move"); base.Move(from, to); }
    public override string? Remove(string path) { Note("remove"); return base.Remove(path); }
}

/// <summary>The loop and its jobs with real files, a pretend server and, where it matters, a pretend clock.</summary>
[Collection(nameof(Snapshots))]
public sealed class DownloadWorkerTests : IDisposable
{
    private readonly string _root = TestTemp.Dir("download-worker").FullName;
    private readonly ICoralApi _api = Make.Api();
    private readonly Links _links = new();
    private readonly WatchedFiles _files;
    private readonly FakeTimeProvider _time = new();
    private string Music => Path.Combine(_root, "music");
    private int _plans;

    public DownloadWorkerTests() => _files = new WatchedFiles(_root) { Saved = index => _saved = index };

    public void Dispose()
    {
        _files.Before = null;
        _links.Hold.Set();
    }

    /// <summary>The signed links.</summary>
    private sealed class Links : HttpMessageHandler
    {
        public ConcurrentQueue<string> Asked { get; } = [];
        public volatile HttpStatusCode Status = HttpStatusCode.OK;
        /// <summary>Closed: a file sends its first bytes and then waits.</summary>
        public ManualResetEventSlim Hold { get; } = new(true);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Asked.Enqueue(request.RequestUri!.AbsolutePath);
            return Task.FromResult(new HttpResponseMessage(Status) { Content = new StreamContent(new Body(Hold)) });
        }

        private sealed class Body(ManualResetEventSlim hold) : MemoryStream([1, 2, 3, 4])
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (Position > 0) while (!hold.IsSet) await Task.Delay(5, ct);
                return await base.ReadAsync(buffer[..1], ct);
            }
        }
    }

    private DownloadStore Store(TimeProvider? time = null) => new(() => _api, Music, _files, _links, time ?? TimeProvider.System);

    private DownloadItem Album(int tracks)
    {
        var id = Guid.NewGuid();
        var list = Enumerable.Range(1, tracks).Select(n => Make.Track($"T{n}", id)).ToList();
        _api.Sync(DownloadScope.Album, id, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(_ =>
        {
            Interlocked.Increment(ref _plans);
            return Task.FromResult(new SyncJobDto
            {
                Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.Now, Scope = SyncJobScope.Album, ScopeId = id,
                Delivery = "original", Quality = "original", Status = SyncJobStatus.Ready,
                Tracks = list.Select(t => new DownloadTrackDto
                {
                    Track = new TrackDto
                    {
                        Id = t.Id, Title = t.Title, DurationInSeconds = 100, TrackNumber = 1, DiscNumber = 1, Artists = t.Artists, Genres = [], Favorited = false, Format = t.Format,
                        Album = new SimpleAlbumDto { Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false },
                    },
                    SearchText = t.Title, Status = DownloadStatus.Ready, Container = "flac", Transcoded = false, FileSizeInBytes = 4, Link = $"/files/{t.Id}",
                }).ToList(),
            });
        });
        return new DownloadItem(DownloadScope.Album, id, "Album", "Album", [id], "original", null, list.Select(t => new DownloadEntry(t)).ToList(), DateTimeOffset.Now);
    }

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
        await Until(() => DateTime.UtcNow > end);
    }

    private static bool IsDownloaded(DownloadStore store, DownloadItem item) => store.State(item.Scope, item.ScopeId) == DownloadState.Downloaded;
    /// <summary>downloads.json, as the app last saved it.</summary>
    private DownloadIndex Saved() => _saved!;
    private volatile DownloadIndex? _saved;

    // MARK: A round that changes nothing waits

    [AvaloniaFact]
    public async Task LinksThatAreAlwaysRefusedAskOnlyAFewTimes()
    {
        var store = Store(_time);
        var item = Album(3);
        _links.Status = HttpStatusCode.Forbidden;
        await store.Download(item);
        await Until(() => _links.Asked.Count == 2);
        await Wait();
        Assert.Equal(2, _links.Asked.Count);
        Assert.Equal(2, _plans);

        _time.Advance(TimeSpan.FromSeconds(31));
        await Until(() => _links.Asked.Count == 3);
        await Wait(100);
        _time.Advance(TimeSpan.FromSeconds(121));
        await Until(() => store.Items.Single().Entries.All(e => e.Error == "HTTP 403"));
        await Wait();
        // Four for the first track, one for each of the others.
        Assert.Equal(6, _links.Asked.Count);
        Assert.Equal(4, _plans);

        // The next download works.
        _links.Status = HttpStatusCode.OK;
        var next = Album(2);
        await store.Download(next);
        await Until(() => IsDownloaded(store, next));
    }

    [AvaloniaFact]
    public async Task ADeleteThatThrowsStopsNothing()
    {
        var store = Store(_time);
        var item = Album(2);
        await store.Download(item);
        await Until(() => IsDownloaded(store, item));
        var tries = 0;
        store.DeleteFile = _ =>
        {
            Interlocked.Increment(ref tries);
            throw new InvalidOperationException("boom");
        };
        await store.Remove(item.Key);
        // Each file at once, and once more by the job. Then they wait.
        await Until(() => tries == 4);
        await Wait();
        Assert.Equal(4, tries);

        var next = Album(2);
        await store.Download(next);
        await Until(() => IsDownloaded(store, next));

        // Tried again later, as a file in use.
        store.DeleteFile = DownloadFiles.Delete;
        Assert.Equal(2, Saved().Deleting!.Count);
        _time.Advance(TimeSpan.FromSeconds(3));
        await Until(() => Saved().Deleting!.Count == 0);
        Assert.Equal(2, Directory.GetFiles(Music).Length);
    }

    [AvaloniaFact]
    public async Task ARoundThatThrowsIsTriedAgain()
    {
        var store = Store(_time);
        await store.Look();
        _files.Before = call =>
        {
            if (call == "names") throw new InvalidOperationException("boom");
        };
        var item = Album(1);
        await store.Download(item);
        _files.Before = null;
        _time.Advance(DownloadStore.LocationRetry + TimeSpan.FromSeconds(1));
        await Until(() => IsDownloaded(store, item));
    }

    // MARK: The window's thread

    [AvaloniaFact]
    public async Task TheWindowsThreadNeverTouchesTheDisk()
    {
        var window = Environment.CurrentManagedThreadId;
        var store = Store();
        var player = new Player(new FakeEngine(), () => _api) { Autoplay = false };
        var shell = new ShellViewModel(player, new SessionStore(Path.Combine(_root, "session")), null, new PreferencesStore(Path.Combine(_root, "prefs")), store) { Api = _api };
        var (first, second) = (Album(3), Album(2));
        _ = store.Download(first);
        _ = new DownloadsPageViewModel(shell);
        shell.StartDownload(DownloadScope.Album, second.ScopeId, "Album", "Album", [], second.Entries.Select(e => e.Track).ToList());
        await Until(() => IsDownloaded(store, first));
        Assert.Equal(12, store.BytesOnDisk);
        Assert.Null(store.MoveTo(Path.Combine(_root, "elsewhere")));
        await store.RemoveTrack(first.Entries[0].Track.Id);
        await store.Remove(first.Key);
        await store.Clear();
        await Until(() => _files.Calls.Count(c => c == "remove") >= 3);
        store.Close();
        Assert.Contains("land", _files.Calls);
        Assert.Contains("move", _files.Calls);
        Assert.DoesNotContain(window, _files.Threads);
    }

    /// <summary>The window is busy while files come: it takes one snapshot after that, the newest.</summary>
    [AvaloniaFact]
    public async Task ABusyWindowTakesOnlyTheNewestSnapshot()
    {
        var store = Store();
        var item = Album(20);
        await store.Download(item);
        var before = store.Version;
        Assert.True(SpinWait.SpinUntil(() => _files.Calls.Count(c => c == "land") == 20, TimeSpan.FromSeconds(10)));
        Thread.Sleep(200);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before + 1, store.Version);
        Assert.True(IsDownloaded(store, item));
    }

    // MARK: Moving the folder

    /// <summary>What the worker did between the first and the last file that moved, and after it.</summary>
    private void AssertOnlyMoves(int files)
    {
        var calls = _files.Calls.ToList();
        var first = calls.IndexOf("move");
        Assert.All(calls.Skip(first).Take(files), c => Assert.Equal("move", c));
        Assert.Equal(files, calls.Count(c => c == "move"));
    }

    [AvaloniaFact]
    public async Task AMoveWaitsForTheRunningDownloadToEnd()
    {
        var store = Store();
        var done = Album(3);
        await store.Download(done);
        await Until(() => IsDownloaded(store, done));
        _links.Hold.Reset();
        var running = Album(2);
        await store.Download(running);
        await Until(() => store.Written > 0);
        var asked = _links.Asked.Count;
        // The .part is gone before the first file moves, and nothing starts before the last one has.
        var partAtFirstMove = true;
        var askedDuringMoves = 0;
        _files.Before = call =>
        {
            if (call == "remove") Thread.Sleep(200); // the stopped download takes its time to clean up
            if (call != "move") return;
            partAtFirstMove = Directory.GetFiles(Music, "*.part").Length > 0;
            askedDuringMoves = _links.Asked.Count;
        };
        var elsewhere = Path.Combine(_root, "elsewhere");
        Assert.Null(store.MoveTo(elsewhere));
        Assert.Equal(elsewhere, store.Location);
        Assert.StartsWith(elsewhere, store.Local(done.Entries[0].Track.Id));
        Assert.False(partAtFirstMove);
        Assert.Equal(asked, askedDuringMoves);
        AssertOnlyMoves(3);

        _links.Hold.Set();
        await Until(() => IsDownloaded(store, running));
        Assert.Equal(5, Directory.GetFiles(elsewhere).Length);
        Assert.Empty(Directory.GetFiles(Music));
    }

    [AvaloniaFact]
    public async Task AMoveWaitsForTheFileBeingDeleted()
    {
        var store = Store();
        var (gone, kept) = (Album(3), Album(2));
        await store.Download(gone);
        await store.Download(kept);
        await Until(() => IsDownloaded(store, gone) && IsDownloaded(store, kept));
        using var deleting = new ManualResetEventSlim();
        var running = 0;
        ConcurrentDictionary<string, bool> tried = [];
        store.DeleteFile = f =>
        {
            if (tried.TryAdd(f, true)) return "in use"; // so the job deletes them
            Interlocked.Increment(ref running);
            deleting.Set();
            Thread.Sleep(100);
            Interlocked.Decrement(ref running);
            return DownloadFiles.Delete(f);
        };
        await store.Remove(gone.Key);
        Assert.True(deleting.Wait(5000));
        var deletesDuringMoves = 0;
        _files.Before = call =>
        {
            if (call == "move") deletesDuringMoves += Volatile.Read(ref running);
        };
        Assert.Null(store.MoveTo(Path.Combine(_root, "elsewhere")));
        Assert.Equal(0, deletesDuringMoves);
        AssertOnlyMoves(2);
        Assert.True(IsDownloaded(store, kept));
        // The rest still goes, in the old folder.
        await Until(() => Directory.GetFiles(Music).Length == 0 && Saved().Deleting!.Count == 0);
    }

    [AvaloniaFact]
    public async Task AFolderThatCantBeUsedLeavesTheRunningDownloadAlone()
    {
        var store = Store();
        _links.Hold.Reset();
        var item = Album(1);
        await store.Download(item);
        await Until(() => store.Written > 0);
        var blocker = Path.Combine(_root, "a-file");
        File.WriteAllText(blocker, "");
        Assert.NotNull(store.MoveTo(Path.Combine(blocker, "x")));
        _links.Hold.Set();
        await Until(() => IsDownloaded(store, item));
        Assert.Single(_links.Asked);
    }

    // MARK: Closing, and commands during a slow job

    [AvaloniaFact]
    public async Task ARemoveJustBeforeClosingIsSaved()
    {
        var store = Store();
        var item = Album(2);
        await store.Download(item);
        await Until(() => IsDownloaded(store, item));
        store.DeleteFile = _ => "Coral closed";
        _ = store.Remove(item.Key);
        store.Close();
        Assert.Empty(Saved().Items);
        Assert.Equal(2, Saved().Deleting!.Count);

        // The next start goes on with the files.
        var next = new DownloadStore(() => null, Music, _root, _links);
        Assert.Empty(next.Items);
        await Until(() => Directory.GetFiles(Music).Length == 0);
    }

    /// <summary>As #495 made it: Remove deletes first, and only a file it couldn't delete is written down.</summary>
    [AvaloniaFact]
    public async Task RemoveWritesDownOnlyWhatItCouldntDelete()
    {
        var store = Store();
        var item = Album(3);
        await store.Download(item);
        await Until(() => IsDownloaded(store, item));
        await store.Look();
        var stuck = store.Local(item.Entries[1].Track.Id)!;
        store.DeleteFile = f =>
        {
            // Nothing is written before the deletes are done.
            if (Saved().Items.Count == 0 && f != stuck) throw new InvalidOperationException("saved too early");
            return f == stuck ? "in use" : DownloadFiles.Delete(f);
        };
        await store.Remove(item.Key);
        Assert.Equal([stuck], Directory.GetFiles(Music));
        Assert.Equal([stuck], Saved().Deleting!);
        Assert.Empty(Saved().Items);
    }

    [AvaloniaFact]
    public async Task CommandsWorkDuringASlowDelete()
    {
        var store = Store();
        var item = Album(1);
        await store.Download(item);
        await Until(() => IsDownloaded(store, item));
        using var slow = new ManualResetEventSlim();
        store.DeleteFile = f =>
        {
            slow.Wait();
            return DownloadFiles.Delete(f);
        };
        await store.Clear();
        var next = Album(2);
        await store.Download(next);
        await Until(() => store.Items.Single().JobId is not null); // planned meanwhile
        await Wait(100);
        Assert.Single(_links.Asked); // the delete never meets a download
        await store.Stop(next.Key);
        Assert.Empty(store.Items);
        await store.Download(next);
        slow.Set();
        await Until(() => IsDownloaded(store, next));
    }

    // MARK: Signing in and out

    /// <summary>Answers what the pages that sign in ask.</summary>
    private sealed class AuthServer : HttpMessageHandler
    {
        public bool NeedsSetup { get; init; }
        /// <summary>Set: the next refresh answers when the test says so.</summary>
        public TaskCompletionSource? Refresh { get; set; }
        public volatile bool TokenExpired;
        public int Refreshes;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            var user = JsonSerializer.Serialize(new LoginResponse
            {
                AccessToken = "new", RefreshToken = "new", DeviceId = Guid.NewGuid(),
                User = new UserDto { Id = Guid.NewGuid(), Username = "sam", Role = UserRole.Admin, HasPassword = true },
            }, CoralApi.Json);
            switch (request.RequestUri!.AbsolutePath)
            {
                case "/api/Auth/status":
                    return Json($$"""{"requiresSetup":{{(NeedsSetup ? "true" : "false")}},"isAuthenticated":false,"localSignInAvailable":false,"instanceId":"test"}""");
                case "/api/Auth/login" or "/api/Auth/register":
                    return Json(user);
                case "/api/Auth/refresh":
                    Interlocked.Increment(ref Refreshes);
                    if (Refresh is { } wait) await wait.Task.ConfigureAwait(false);
                    TokenExpired = false;
                    return Json(user);
                default:
                    return new HttpResponseMessage(TokenExpired ? HttpStatusCode.Unauthorized : HttpStatusCode.NotFound);
            }
        }

        private static HttpResponseMessage Json(string body) => new(HttpStatusCode.OK) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
    }

    private ShellViewModel App(AuthServer server, DownloadStore store)
    {
        ShellViewModel? shell = null;
        var player = new Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        shell = new ShellViewModel(player, new SessionStore(_root), null, new PreferencesStore(_root), store) { ApiHandler = server };
        shell.SignIn.Handler = server;
        shell.SignIn.AskDelay = TimeSpan.Zero;
        return shell;
    }

    /// <summary>The list's save is slow, and the page closes before it is done: nothing opens over what is there now.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task APageThatClosedMeanwhileDoesntSignIn(bool setup)
    {
        var server = new AuthServer { NeedsSetup = setup };
        var shell = App(server, Store());
        shell.SignIn.Server = "10.255.255.1:1";
        shell.SignIn.Username = "sam";
        shell.SignIn.Password = "secret";
        await shell.SignIn.Asking;
        using var saving = new ManualResetEventSlim();
        using var saved = new ManualResetEventSlim();
        _files.Before = call =>
        {
            if (call != "save") return;
            saving.Set();
            saved.Wait();
        };
        Task signingIn;
        if (setup)
        {
            shell.StartSetup(new Uri("http://10.255.255.1:1/"), "10.255.255.1:1", "sam", "secret");
            signingIn = shell.Setup!.ContinueCommand.ExecuteAsync(null);
        }
        else signingIn = shell.SignIn.SubmitCommand.ExecuteAsync(null);
        await Until(() => saving.IsSet);
        if (setup) shell.Setup!.ChangeServerCommand.Execute(null);
        else shell.SignIn.UseThisComputerCommand.Execute(null);
        saved.Set();
        await signingIn;
        Assert.False(shell.IsSignedIn);
        Assert.Null(shell.Setup);
        Assert.Null(new SessionStore(_root).Load());
    }

    /// <summary>The worker's request renews the token off the window's thread, and Sign out comes in between.</summary>
    [AvaloniaTheory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ATokenRenewedByADownloadIsSavedUnlessTheUserSignedOut(bool signsOut)
    {
        var server = new AuthServer();
        var shell = App(server, Store());
        await shell.SignedIn(new Uri("http://10.255.255.1:1/"), "10.255.255.1:1", new LoginResponse
        {
            AccessToken = "old", RefreshToken = "old", DeviceId = Guid.NewGuid(),
            User = new UserDto { Id = Guid.NewGuid(), Username = "jp", Role = UserRole.User, HasPassword = true },
        });
        await Wait(100);
        var before = server.Refreshes;
        server.Refresh = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        server.TokenExpired = true;
        var api = shell.Api!;
        var request = Task.Run(async () =>
        {
            try { await api.CancelSync(Guid.NewGuid()); }
            catch (CoralApiException) { }
        });
        await Until(() => server.Refreshes > before);
        Task signingOut = Task.CompletedTask;
        if (signsOut)
        {
            signingOut = shell.SignOutHereCommand.ExecuteAsync(null);
            Assert.False(shell.SignOutHereCommand.CanExecute(null)); // from the first click
            await Until(() => new SessionStore(_root).Load() is null);
        }
        server.Refresh.SetResult();
        await request;
        await signingOut;
        await Wait(50);
        Assert.Equal(signsOut ? null : "new", new SessionStore(_root).Load()?.AccessToken);
    }
}
