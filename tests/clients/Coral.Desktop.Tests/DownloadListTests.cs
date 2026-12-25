using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>The rules of the downloads, with no disk, no network and no waiting.</summary>
public class DownloadListTests
{
    private static readonly Uri Server = new("http://10.255.255.1:1/");
    private static readonly string Music = Path.Combine(Path.GetTempPath(), "coral-list-tests", "music");

    private static TimeSpan At(double seconds) => TimeSpan.FromSeconds(seconds);

    /// <summary>A list with a pretend disk and server.</summary>
    private sealed class World
    {
        public DownloadList List { get; } = new(Music, new DownloadIndex([]));
        /// <summary>The names on the disk.</summary>
        public HashSet<string> Disk { get; } = [];
        public bool Away { get; set; }
        public TimeSpan Now { get; set; }

        public DownloadItem Album(params SimpleTrackDto[] tracks)
        {
            var id = Guid.NewGuid();
            return new DownloadItem(DownloadScope.Album, id, "Album", "Album", [id], "original", null, tracks.Select(t => new DownloadEntry(t)).ToList(), DateTimeOffset.UnixEpoch);
        }

        public void Look() => List.Seen(Away ? null : [.. Disk]);

        /// <summary>A round of the worker: the next job.</summary>
        public DownloadJob? Next()
        {
            Look();
            return List.Next(Now, Server);
        }

        public FetchJob? NextFile() => (FetchJob?)Next();

        /// <summary>The server answers every plan that is due.</summary>
        /// <returns>How many it was asked for.</returns>
        public int Answer()
        {
            var n = 0;
            for (; List.NextPlan(Now) is { } plan; n++) List.Planned(plan, Job(plan.Item));
            return n;
        }

        public DownloadItem Downloading(params SimpleTrackDto[] tracks)
        {
            var item = Album(tracks);
            List.Download(item, Now);
            Assert.Equal(1, Answer());
            return item;
        }

        public void Save(FetchJob job)
        {
            Disk.Add(Path.GetFileName(job.File));
            List.Fetched(job, new FetchResult.Saved(4), Now);
        }

        public DownloadEntry Entry(SimpleTrackDto t) => List.Items.SelectMany(i => i.Entries).First(e => e.Track.Id == t.Id);
    }

    private static SyncJobDto Job(DownloadItem item, string link = "/files/x") => new()
    {
        Id = Guid.NewGuid(), CreatedAt = DateTimeOffset.UnixEpoch, Scope = SyncJobScope.Album, ScopeId = item.ScopeId,
        Delivery = "original", Quality = "original", Status = SyncJobStatus.Ready,
        Tracks = item.Entries.Select(e => new DownloadTrackDto
        {
            Track = new TrackDto
            {
                Id = e.Track.Id, Title = e.Track.Title, DurationInSeconds = 1, TrackNumber = 1, DiscNumber = 1, Artists = [], Genres = [], Favorited = false, Format = e.Track.Format,
                Album = new SimpleAlbumDto { Id = item.ScopeId, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false },
            },
            SearchText = "", Status = DownloadStatus.Ready, Container = "flac", Transcoded = false, FileSizeInBytes = 4, Link = link,
        }).ToList(),
    };

    // MARK: Refused links

    [Theory]
    [InlineData(403)]
    [InlineData(404)]
    [InlineData(410)]
    public void ARefusedLinkWaitsLongerEachTimeAndThenGivesTheTrackTheError(int code)
    {
        var w = new World();
        var (a, b) = (Make.Track("A"), Make.Track("B"));
        w.Downloading(a, b);

        void Refused(SimpleTrackDto expected)
        {
            var job = w.NextFile()!;
            Assert.Equal(expected.Id, job.TrackId);
            w.List.Fetched(job, new FetchResult.Refused(code), w.Now);
        }

        // An old link: planned again at once.
        Refused(a);
        Assert.Equal(1, w.Answer());
        // The new link too: 30 s, then 2 min.
        foreach (var wait in new[] { 30, 120 })
        {
            Refused(a);
            Assert.Null(w.Next());
            Assert.Equal(w.Now + At(wait), w.List.WakeAt(w.Now));
            w.Now += At(wait - 1);
            Assert.Equal(0, w.Answer());
            Assert.Null(w.Next());
            w.Now += At(1);
            Assert.Equal(1, w.Answer());
        }
        Refused(a);
        Assert.Equal($"HTTP {code}", w.Entry(a).Error);
        Assert.Equal(0, w.Answer());

        // The next track gets it at once.
        Refused(b);
        Assert.Equal($"HTTP {code}", w.Entry(b).Error);
        Assert.Null(w.Next());
        w.Now += TimeSpan.FromDays(1);
        Assert.Equal(0, w.Answer());
        Assert.Null(w.Next());
    }

    /// <summary>Refuses the next file until its track has the error.</summary>
    private static void RefuseToTheEnd(World w, SimpleTrackDto track)
    {
        for (var i = 0; i < 4; i++)
        {
            var job = w.NextFile()!;
            Assert.Equal(track.Id, job.TrackId);
            w.List.Fetched(job, new FetchResult.Refused(403), w.Now);
            w.Now = w.List.WakeAt(w.Now) ?? w.Now;
            w.Answer();
        }
        Assert.Equal("HTTP 403", w.Entry(track).Error);
    }

    [Fact]
    public void ASavedTrackStartsTheCountAgainAndTheErrorOfAnotherStays()
    {
        var w = new World();
        var (a, b, c) = (Make.Track("A"), Make.Track("B"), Make.Track("C"));
        var item = w.Downloading(a, b, c);
        RefuseToTheEnd(w, a);
        w.Save(w.NextFile()!); // B

        // C's link is old: one new plan, and A keeps its error in it.
        w.List.Fetched(w.NextFile()!, new FetchResult.Refused(403), w.Now);
        Assert.Equal(1, w.Answer());
        Assert.Equal("HTTP 403", w.Entry(a).Error);
        Assert.Null(w.Entry(c).Error);
        w.Save(w.NextFile()!);
        Assert.Null(w.Next());

        // A new Download clears it.
        w.List.Download(item, w.Now);
        w.Answer();
        Assert.Equal(a.Id, w.NextFile()!.TrackId);
    }

    [Fact]
    public void AnErrorStaysAfterARestartAndTheCountDoesnt()
    {
        var w = new World();
        var (a, b) = (Make.Track("A"), Make.Track("B"));
        w.Downloading(a, b);
        RefuseToTheEnd(w, a);

        var again = new DownloadList(Music, w.List.Index);
        again.Resume(At(0));
        again.Seen([]);
        var job = (FetchJob)again.Next(At(0), Server)!;
        Assert.Equal(b.Id, job.TrackId);
        again.Fetched(job, new FetchResult.Refused(403), At(0));
        var plan = again.NextPlan(At(0));
        Assert.NotNull(plan); // the first refusal: at once
        Assert.True(again.Planned(plan, Job(plan.Item)));
        Assert.Equal("HTTP 403", again.Items.Single().Entries[0].Error);
    }

    [Fact]
    public void AReconnectStartsTheCountAgain()
    {
        var w = new World();
        w.Downloading(Make.Track("A"));
        w.List.Fetched(w.NextFile()!, new FetchResult.Refused(403), w.Now);
        w.Answer();
        w.List.Fetched(w.NextFile()!, new FetchResult.Refused(403), w.Now); // waits 30 s
        Assert.Equal(0, w.Answer());
        w.List.Resume(w.Now);
        Assert.Equal(1, w.Answer());
        w.List.Fetched(w.NextFile()!, new FetchResult.Refused(403), w.Now);
        Assert.Equal(1, w.Answer()); // at once: the first again
    }

    [Fact]
    public void OtherDownloadsGoOnWhileOneWaits()
    {
        var w = new World();
        var (a, b) = (Make.Track("A"), Make.Track("B"));
        w.Downloading(a);
        w.Downloading(b);
        w.List.Fetched(w.NextFile()!, new FetchResult.Refused(403), w.Now);
        w.Answer();
        w.List.Fetched(w.NextFile()!, new FetchResult.Refused(403), w.Now);
        Assert.Equal(b.Id, w.NextFile()!.TrackId);
    }

    // MARK: Deleting

    [Fact]
    public void ADeleteThatFailsWaitsAndNothingIsWrittenToItsPath()
    {
        var w = new World();
        var a = Make.Track("A");
        var item = w.Downloading(a);
        w.Save(w.NextFile()!);
        w.List.Delete(w.List.Remove(item.Key).Files, w.Now); // in use
        w.List.Download(item, w.Now);
        w.Answer();
        var job = Assert.IsType<DeleteJob>(w.Next());
        Assert.True(job.Logs);
        w.List.Deleted([], w.Now);
        Assert.Null(w.Next());
        Assert.Equal(w.Now + At(2), w.List.WakeAt(w.Now));

        w.Now += At(2);
        Assert.False(Assert.IsType<DeleteJob>(w.Next()).Logs);
        w.List.Deleted([], w.Now);
        Assert.Equal(w.Now + DownloadStore.LocationRetry, w.List.WakeAt(w.Now));

        // Gone, but downloads.json can't say so yet: the path stays taken.
        w.Now += DownloadStore.LocationRetry;
        job = Assert.IsType<DeleteJob>(w.Next());
        w.Disk.Clear();
        w.List.Deleted(job.Files, w.Now);
        w.List.NotFreed(job.Files, w.Now);
        Assert.Null(w.Next());
        w.Now += DownloadStore.LocationRetry;
        w.List.Deleted(Assert.IsType<DeleteJob>(w.Next()).Files, w.Now);
        Assert.IsType<FetchJob>(w.Next());
    }

    [Fact]
    public void ClearThatCantBeSavedChangesNothing()
    {
        var w = new World();
        w.List.Own(new DownloadOwner(Guid.NewGuid(), "jp"));
        w.Downloading(Make.Track("A"), Make.Track("B"));
        w.Save(w.NextFile()!);
        var running = w.NextFile()!;
        var before = w.List.Index;
        w.Look();
        w.List.Clear(next: null);
        Assert.Equal(3, w.List.Index.Deleting!.Count); // the file, and the running one with its .part
        w.List.Restore(before);
        Assert.Equal(before.Items, w.List.Items);
        Assert.Equal(before.Owner, w.List.Owner);
        Assert.Empty(w.List.Index.Deleting!);
        Assert.True(w.List.Wants(running));
        w.Save(running);
        Assert.Equal(2, w.List.Local.Count);
    }

    [Fact]
    public void ASharedTrackKeepsItsFile()
    {
        var w = new World();
        var (shared, only) = (Make.Track("Shared"), Make.Track("Only"));
        var album = w.Downloading(shared, only);
        w.Downloading(shared);
        w.Save(w.NextFile()!);
        w.Save(w.NextFile()!);
        Assert.Null(w.Next());
        Assert.Contains(only.Id.ToString(), Assert.Single(w.List.Remove(album.Key).Files));
        Assert.Empty(w.List.Index.Deleting!); // only a file that can't be deleted is written down
        Assert.True(w.List.Local.ContainsKey(shared.Id));
    }

    [Fact]
    public void AFileThatLandsAfterClearGoes()
    {
        var w = new World();
        var a = Make.Track("A");
        var item = w.Downloading(a);
        var running = w.NextFile()!;
        w.Look();
        w.List.Clear(next: null);
        w.List.Cleared(w.Now);
        Assert.False(w.List.Wants(running));
        // The next user downloads the same track before the old file ended.
        w.List.Download(item, w.Now);
        w.Answer();
        w.Save(running);
        Assert.Empty(w.List.Local);
        Assert.Contains(running.File, Assert.IsType<DeleteJob>(w.Next()).Files);
    }

    [Fact]
    public void AFileThatLandsAfterRemoveIsDeletedNow()
    {
        var w = new World();
        var item = w.Downloading(Make.Track("A"));
        var running = w.NextFile()!;
        w.List.Remove(item.Key);
        Assert.Equal(running.File, w.List.Fetched(running, new FetchResult.Saved(4), w.Now));
        Assert.Empty(w.List.Index.Deleting!);
    }

    // MARK: Whose downloads

    [Fact]
    public void AnotherAccountIsKnownByIdElseByName()
    {
        var (jp, sam) = (Guid.NewGuid(), Guid.NewGuid());
        var list = new DownloadList(Music, new DownloadIndex([]));
        Assert.False(list.IsOther(new DownloadOwner(sam, "sam"))); // no owner saved
        list.Own(new DownloadOwner(null, "jp"));
        Assert.False(list.IsOther(new DownloadOwner(jp, "jp")));
        Assert.True(list.IsOther(new DownloadOwner(sam, "sam")));
        list.Own(new DownloadOwner(jp, "jp"));
        Assert.False(list.IsOther(new DownloadOwner(jp, "renamed")));
        Assert.True(list.IsOther(new DownloadOwner(sam, "jp")));
    }

    // MARK: The rule

    [Fact]
    public void AFileTheFolderNeverShowsIsNotFetchedWithoutEnd()
    {
        var w = new World();
        w.Downloading(Make.Track("A"));
        // Saved, says the job, and the listing never has it.
        w.List.Fetched(w.NextFile()!, new FetchResult.Saved(4), w.Now);
        Assert.Null(w.Next());
        Assert.NotNull(w.List.WakeAt(w.Now));
    }

    [Fact]
    public void ABadLinkIsAnErrorBeforeAnyJob()
    {
        var w = new World();
        var item = w.Album(Make.Track("A"));
        w.List.Download(item, w.Now);
        var plan = w.List.NextPlan(w.Now)!;
        w.List.Planned(plan, Job(item, "http://[bad"));
        Assert.Null(w.Next());
        Assert.Equal("The server sent a bad link.", w.List.Items.Single().Entries.Single().Error);
    }

    private sealed record Given(string Job, TimeSpan At, int Commands);

    /// <summary>
    /// Commands and ends of jobs in any order. The same file never comes back at the same moment without a command, unless
    /// the server gave a new link for it; that happens once. And with no more commands, every run ends: all is saved, has
    /// an error, or waits for a wake-up from outside.
    /// </summary>
    [Fact]
    public void WorkNeverComesBackAtOnceAndEveryRunEnds()
    {
        for (var seed = 0; seed < 4000; seed++)
        {
            try { Run(new Random(seed)); }
            catch (Exception e) { throw new Exception($"seed {seed}: {e.Message}", e); }
        }
    }

    private static void Run(Random random)
    {
        var w = new World();
        var tracks = Enumerable.Range(0, 5).Select(n => Make.Track($"T{n}")).ToArray();
        var albums = Enumerable.Range(0, 3).Select(_ => w.Album(tracks.Where(_ => random.Next(2) == 0).DefaultIfEmpty(tracks[0]).ToArray())).ToArray();
        Dictionary<string, int> given = [];
        TimeSpan? moment = null;
        var plans = 0;
        // Some runs have a world where one thing always goes wrong.
        FetchResult? always = random.Next(8) switch
        {
            0 => new FetchResult.Refused(403),
            1 => new FetchResult.Threw(),
            2 => new FetchResult.FolderAway("away"),
            3 => new FetchResult.ServerAway(),
            4 => new FetchResult.Failed("HTTP 500"),
            _ => null,
        };
        var deletesFail = random.Next(4) == 0;

        void Remove(IEnumerable<string> files)
        {
            foreach (var f in files)
                if (deletesFail || random.Next(4) == 0) w.List.Delete([f], w.Now);
                else w.Disk.Remove(Path.GetFileName(f));
        }

        void Command()
        {
            var key = albums[random.Next(albums.Length)].Key;
            switch (random.Next(9))
            {
                case 0 or 1 or 2: w.List.Download(albums.First(a => a.Key == key), w.Now); break;
                case 3: w.List.Stop(key); break;
                case 4: Remove(w.List.Remove(key).Files); break;
                case 5: Remove(w.List.RemoveTrack(tracks[random.Next(tracks.Length)].Id).Files); break;
                case 6: w.List.Resume(w.Now); break;
                case 7:
                    w.Look();
                    w.List.Clear(null);
                    w.List.Cleared(w.Now);
                    break;
                case 8:
                    w.List.Offline = !w.List.Offline;
                    if (!w.List.Offline) w.List.Resume(w.Now);
                    break;
            }
            given.Clear();
            plans = 0;
        }

        void End(DownloadJob job)
        {
            if (job is DeleteJob delete)
            {
                var gone = delete.Files.Where(_ => !deletesFail && random.Next(4) > 0).ToList();
                foreach (var f in gone) w.Disk.Remove(Path.GetFileName(f));
                w.List.Deleted(gone, w.Now);
                if (random.Next(10) == 0) w.List.NotFreed(gone, w.Now);
                return;
            }
            var fetch = (FetchJob)job;
            var result = always ?? random.Next(9) switch
            {
                0 => new FetchResult.Refused(410),
                1 => new FetchResult.Threw(),
                2 => new FetchResult.FolderAway("away"),
                3 => new FetchResult.ServerAway(),
                4 => new FetchResult.Failed("HTTP 500"),
                5 => new FetchResult.Refused(403) { Leftover = fetch.Part },
                _ => new FetchResult.Saved(4),
            };
            // Now and then the folder never shows the file.
            if (result is FetchResult.Saved && random.Next(20) > 0) w.Disk.Add(Path.GetFileName(fetch.File));
            if (w.List.Fetched(fetch, result, w.Now) is { } unwanted) Remove([unwanted]);
        }

        // Rounds as the worker runs them, with commands while a job runs.
        bool Rounds(int commands)
        {
            for (var round = 0; round < 5000; round++)
            {
                if (moment != w.Now)
                {
                    moment = w.Now;
                    given.Clear();
                    plans = 0;
                }
                if (commands > 0 && random.Next(3) == 0)
                {
                    commands--;
                    Command();
                }
                w.Away = random.Next(10) == 0;
                if (w.Next() is { } job)
                {
                    if (commands > 0 && random.Next(4) == 0)
                    {
                        commands--;
                        Command();
                    }
                    var id = job is FetchJob f ? f.File : "delete";
                    given[id] = given.GetValueOrDefault(id) + 1;
                    // Once more after the first refusal, which plans again at once. Each download with the track counts its own.
                    Assert.True(given[id] <= (job is FetchJob ? 2 * albums.Length : tracks.Length * 3), $"{id} came back {given[id]} times at {w.Now}");
                    End(job);
                    continue;
                }
                var before = plans;
                for (; w.List.NextPlan(w.Now) is { } plan; plans++)
                    if (random.Next(10) == 0) w.List.NotPlanned(plan);
                    else w.List.Planned(plan, Job(plan.Item));
                Assert.True(plans <= albums.Length * 3, $"{plans} plans at {w.Now}");
                if (plans > before) continue;
                if (commands > 0) continue;
                // Nothing to do now: the time moves on, or the run has ended.
                if (w.List.WakeAt(w.Now) is not { } at) return true;
                Assert.True(at > w.Now);
                w.Now = at;
                // A world where a delete or the folder always fails tries on for ever, but slowly.
                if (w.Now > TimeSpan.FromHours(2)) return true;
            }
            return false;
        }

        Assert.True(Rounds(commands: random.Next(1, 12)), "it goes on without end");
        if (w.Now > TimeSpan.FromHours(2)) Assert.True(deletesFail || always is FetchResult.Threw or FetchResult.FolderAway, "it should have ended");
        else if (!w.List.Offline)
            // What is left waits for a reconnect: the server was away.
            Assert.All(w.List.Items, i => Assert.True(w.List.IsStalled(i) || i.Entries.All(e => w.List.Local.ContainsKey(e.Track.Id) || e.Error is not null || e.Link is null),
                $"{i.Key} waits for nothing"));
    }
}
