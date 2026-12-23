using System.Diagnostics;
using Coral.Database;
using Coral.Services.ChannelWrappers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Api.EmbeddedTests;

/// <summary>What the library held after a stop, or after a whole scan.</summary>
/// <param name="Seconds">How long the stop, or the scan, took.</param>
/// <param name="Unfinished">Tracks without an artist or a file row: what a save that was cut off would leave.</param>
public record ScannedLibrary(double Seconds, int Tracks, int Albums, int Unfinished, bool Finished);

/// <summary>Stops the built-in server in the middle of a scan, more than once, then lets a scan finish.</summary>
public static class StopWhileScanning
{
    // Under 1,000 tracks: a larger new folder waits for the GPU question on a computer with an NVIDIA GPU.
    public const int Albums = 90;
    public const int TracksPerAlbum = 10;

    /// <param name="deadFile">Adds a file that never answers when it is read (not on Windows).</param>
    public static async Task<List<ScannedLibrary>> Run(string folder, bool deadFile)
    {
        var music = Path.Combine(Path.GetDirectoryName(folder)!, Path.GetFileName(folder) + "-music");
        if (deadFile) return [await StopAtADeadFile(folder, music)];

        MakeMusic(music);
        // Files each scan reads before its stop. A batch is 50 folders (500 files): the second scan saves one.
        var results = new List<ScannedLibrary>();
        foreach (var tracks in new[] { 1, 550, 300 })
            results.Add(await StopAt(folder, music, tracks, first: results.Count == 0));
        results.Add(await ScanToTheEnd(folder, music));
        results.Add(await ScanToTheEnd(folder, music));
        return results;
    }

    private static Task<EmbeddedCoral> Start(string folder) => CoralHost.StartEmbedded(new EmbeddedCoralOptions
    {
        DataDirectory = folder,
        ConfigureServices = NoModelDownload.Use,
    });

    /// <summary>Scans until so many of this scan's tracks were read, then stops the server.</summary>
    private static async Task<ScannedLibrary> StopAt(string folder, string music, int tracks, bool first)
    {
        var coral = await Start(folder);
        var scan = await BeginScan(coral, music, first);
        await Until(() => Progress(coral, scan) >= tracks);
        var clock = Stopwatch.StartNew();
        await coral.DisposeAsync();
        clock.Stop();
        return await Look(folder, clock.Elapsed);
    }

    /// <summary>
    /// A named pipe among the music: who opens it to read waits until someone opens it to write, which nobody does here. So
    /// it is a file on a dead network drive. Linux only, as its /proc says when a thread waits in there.
    /// </summary>
    private static async Task<ScannedLibrary> StopAtADeadFile(string folder, string music)
    {
        var dead = Path.Combine(Directory.CreateDirectory(Path.Combine(music, "Dead")).FullName, "dead.wav");
        using (var mkfifo = Process.Start("mkfifo", [dead])) await mkfifo.WaitForExitAsync();
        var coral = await Start(folder);
        await BeginScan(coral, music, first: true);
        await Until(AThreadWaitsForAPipe);
        var clock = Stopwatch.StartNew();
        await coral.DisposeAsync();
        clock.Stop();
        return await Look(folder, clock.Elapsed);
    }

    /// <summary>wait_for_partner is where the kernel keeps a thread that opened a named pipe with nobody at the other end.</summary>
    private static bool AThreadWaitsForAPipe() =>
        Directory.GetDirectories("/proc/self/task").Any(thread => WaitsIn(thread) == "wait_for_partner");

    private static string WaitsIn(string thread)
    {
        try
        {
            return File.ReadAllText(Path.Combine(thread, "wchan"));
        }
        catch (IOException)
        {
            return ""; // the thread has just ended
        }
    }

    private static async Task<ScannedLibrary> ScanToTheEnd(string folder, string music)
    {
        TimeSpan took;
        await using (var coral = await Start(folder))
        {
            var clock = Stopwatch.StartNew();
            await BeginScan(coral, music, first: false);
            await using var scope = coral.App.Services.CreateAsyncScope();
            var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
            var before = await context.MusicLibraries.AsNoTracking().Select(l => l.LastScan).SingleAsync();
            while (await context.MusicLibraries.AsNoTracking().Select(l => l.LastScan).SingleAsync() == before) await Task.Delay(20);
            took = clock.Elapsed;
        }
        return await Look(folder, took);
    }

    private static async Task<Guid> BeginScan(EmbeddedCoral coral, string music, bool first)
    {
        if (first)
        {
            using var api = new CoralApi(new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress });
            api.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));
            await api.Post("api/music-folders", new { path = music });
            var reporter = coral.App.Services.GetRequiredService<IScanReporter>();
            await Until(() => reporter.GetActiveScans().Count > 0);
            return reporter.GetActiveScans().First().RequestId;
        }

        await using var scope = coral.App.Services.CreateAsyncScope();
        var library = await scope.ServiceProvider.GetRequiredService<CoralDbContext>().MusicLibraries.AsNoTracking().SingleAsync();
        var id = Guid.NewGuid();
        await coral.App.Services.GetRequiredService<IScanChannel>().GetWriter().WriteAsync(
            new ScanJob(Library: library, Type: ScanType.Index, Incremental: false, RequestId: id, Trigger: ScanTrigger.Scheduled));
        return id;
    }

    /// <summary>The files this scan has read, or -1 before it has listed them.</summary>
    private static int Progress(EmbeddedCoral coral, Guid scan) =>
        coral.App.Services.GetRequiredService<IScanReporter>().GetActiveScans().FirstOrDefault(s => s.RequestId == scan) is { } s
            ? s.TracksAdded + s.TracksUpdated
            : -1;

    private static async Task Until(Func<bool> done)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (!done())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException("The scan never came this far");
            await Task.Delay(5);
        }
    }

    /// <summary>Reads the database file itself, as the next start finds it.</summary>
    private static async Task<ScannedLibrary> Look(string folder, TimeSpan took)
    {
        await using var context = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite($"Data Source={Path.Combine(folder, "coral.db")};Pooling=False").Options);
        var tracks = await context.Tracks.CountAsync();
        var files = await context.AudioFiles.CountAsync();
        var withoutArtist = await context.Tracks.CountAsync(t => !t.Artists.Any());
        var lastScan = await context.MusicLibraries.Select(l => l.LastScan).SingleAsync();
        return new ScannedLibrary(took.TotalSeconds, tracks, await context.Albums.CountAsync(), withoutArtist + Math.Abs(files - tracks),
            lastScan > DateTime.UnixEpoch);
    }

    /// <summary>Tagged albums in folders of their own. One file per album is tagged, the others are its copies.</summary>
    private static void MakeMusic(string music)
    {
        for (var a = 0; a < Albums; a++)
        {
            var album = Directory.CreateDirectory(Path.Combine(music, $"Album {a:000}")).FullName;
            var first = Path.Combine(album, "00.wav");
            StopWhileAnalysing.WriteTone(first, seconds: 1);
            var tags = new ATL.Track(first) { Title = "Tone", Artist = $"Artist {a % 40}", Album = $"Album {a}", AlbumArtist = $"Artist {a % 40}" };
            tags.Save();
            for (var t = 1; t < TracksPerAlbum; t++) File.Copy(first, Path.Combine(album, $"{t:00}.wav"));
        }
    }
}
