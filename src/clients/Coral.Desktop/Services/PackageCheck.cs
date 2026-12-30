using System.Diagnostics;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Services;

/// <summary>What <see cref="PackageCheck"/> checks besides the server, the scan and reading a track.</summary>
public sealed record PackageCheckOptions(string MusicFolder)
{
    /// <summary>ffmpeg and ffprobe must be the app's own (in <see cref="AppContext.BaseDirectory"/>).</summary>
    public bool BundledPrograms { get; init; } = true;

    /// <summary>libmpv loads and plays the track's file with no audio output.</summary>
    public bool Playback { get; init; } = true;

    /// <summary>Waits for sound analysis of a track: the model download, ONNX Runtime and DuckDB.</summary>
    public bool SoundAnalysis { get; init; } = true;

    public TimeSpan ScanTimeout { get; init; } = TimeSpan.FromMinutes(3);
    public TimeSpan AnalysisTimeout { get; init; } = TimeSpan.FromMinutes(10);
}

/// <summary>
/// <c>Coral.Desktop --check-package &lt;music folder&gt;</c>: CI runs it on each packaged app, on a runner with no .NET.
/// It starts the built-in server as "Use this computer" does, adds the folder, and checks what the package bundles:
/// reading a track, artwork, transcoding with its ffmpeg, sound analysis and libmpv. One line per step; 0 when all
/// pass. The data folders come from CORAL_Paths__Data and CORAL_DESKTOP_DATA.
/// </summary>
public static class PackageCheck
{
    public const string Argument = "--check-package";

    /// <summary>The check's exit code. Runs before the app's window and its one-per-user lock.</summary>
    public static int FromArguments(string[] args, TextWriter output)
    {
        var index = Array.IndexOf(args, Argument);
        if (index < 0 || index + 1 >= args.Length)
        {
            output.WriteLine($"Usage: Coral.Desktop {Argument} <music folder>");
            return 2;
        }
        // For CI: which key this build's updates must be signed with ("none" in a build without one).
        output.WriteLine($"update key: {UpdateKey.Fingerprint(UpdateKey.Current)}");
        var options = new PackageCheckOptions(Path.GetFullPath(args[index + 1]));
        return Task.Run(async () =>
        {
            await using var local = new ThisComputer();
            return await Run(local, options, output) ? 0 : 1;
        }).GetAwaiter().GetResult();
    }

    /// <summary>Runs every step on <paramref name="local"/>, which this starts. False after the first failed step.</summary>
    public static async Task<bool> Run(ThisComputer local, PackageCheckOptions options, TextWriter output, CancellationToken ct = default)
    {
        var step = "Start the server";
        try
        {
            var start = await local.Start(ct);
            if (!start.Ok) throw new CheckFailed($"The problem is {start.Problem}.");
            await local.SignIn(ct);
            output.WriteLine("Server started");

            var api = new CoralApi(ThisComputer.Base, new Tokens("set-by-the-handler", null), _ => { }, () => { },
                handler: local.Handler);
            using var http = new HttpClient(local.Handler, disposeHandler: false) { BaseAddress = ThisComputer.Base };

            step = "Scan the folder";
            var folders = await api.MusicFolders(ct);
            // CI's update test runs the check again on the same data after an update: the folder is still there.
            output.WriteLine($"Music folders already added: {folders.Count}");
            if (!folders.Any(f => SamePath(f.Path, options.MusicFolder)))
                await api.AddMusicFolders(new AddMusicFoldersRequest { Folders = [new AddMusicFolderRequest { Path = options.MusicFolder }] }, ct);
            var albums = await WaitForAlbums(api, options.ScanTimeout, ct);
            output.WriteLine($"Scanned {albums.Count} albums");

            step = "Read a track";
            var track = (await api.AllTracks(ct)).FirstOrDefault() ?? throw new CheckFailed("The library has no tracks.");
            var original = await api.Stream(track.Id, "original", "original", ct: ct);
            var bytes = await Read(http, api.Resolve(original.Link), ct);
            output.WriteLine($"Read {track.Title} ({bytes} bytes)");

            step = "Read artwork";
            var artwork = albums.Select(a => a.Artworks?.Medium).FirstOrDefault(a => a is { Length: > 0 })
                ?? throw new CheckFailed("No album has artwork.");
            await Read(http, api.Resolve(artwork), ct);
            output.WriteLine("Read artwork");

            step = "Find ffmpeg";
            foreach (var program in new[] { "ffmpeg", "ffprobe" })
            {
                var path = Coral.Encoders.CommonEncoderMethods.FindProgram(program)
                    ?? throw new CheckFailed($"{program} is not next to the app or on PATH.");
                if (options.BundledPrograms && !SamePath(Path.GetDirectoryName(path)!, AppContext.BaseDirectory))
                    throw new CheckFailed($"{program} is {path}, outside the app's folder.");
                output.WriteLine($"{program}: {path}");
            }

            step = "Transcode to AAC";
            var hls = await api.Stream(track.Id, "hls:fmp4", "aac:256", ct: ct);
            var playlistUri = api.Resolve(hls.Link)!;
            var playlist = await http.GetStringAsync(playlistUri, ct);
            var segment = playlist.Split('\n').Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'))
                ?? throw new CheckFailed("The playlist has no segment.");
            await Read(http, new Uri(playlistUri, segment), ct);
            output.WriteLine("Transcoded to AAC");

            if (options.SoundAnalysis)
            {
                step = "Sound analysis";
                await WaitForAnalysis(api, options.AnalysisTimeout, ct);
                output.WriteLine("Sound analysis done");
            }

            if (options.Playback)
            {
                step = "Play with libmpv";
                var file = await local.FileOf(track.Id, ct) ?? throw new CheckFailed("The track has no file on this computer.");
                await Task.Run(() => PlayFile(file, ct), ct);
                output.WriteLine($"libmpv played {track.Title}");
                step = "Stop the player";
                await StopTheEngine().WaitAsync(TimeSpan.FromSeconds(15), ct);
                output.WriteLine("The player stopped");
            }

            output.WriteLine("Check passed");
            return true;
        }
        catch (Exception e)
        {
            output.WriteLine($"Check failed: {step}. {(e is CheckFailed ? e.Message : e.ToString())}");
            return false;
        }
    }

    private sealed class CheckFailed(string message) : Exception(message);

    private static bool SamePath(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)),
            OperatingSystem.IsLinux() ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase);

    private static async Task<long> Read(HttpClient http, Uri? uri, CancellationToken ct)
    {
        if (uri is null) throw new CheckFailed("The server gave no link.");
        using var response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode) throw new CheckFailed($"{uri.AbsolutePath} answered {(int)response.StatusCode}.");
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, ct)) > 0) total += read;
        if (total == 0) throw new CheckFailed($"{uri.AbsolutePath} is empty.");
        return total;
    }

    /// <summary>Until the folder's scan has indexed its tracks and the album count stays the same.</summary>
    private static async Task<IReadOnlyList<SimpleAlbumDto>> WaitForAlbums(ICoralApi api, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        var last = -1;
        while (true)
        {
            var albums = await api.AllAlbums(ct);
            var folders = await api.MusicFolders(ct);
            var indexed = folders.Count > 0 && folders.All(f => f.Scan is null
                || f.Scan.TracksAdded + f.Scan.TracksUpdated + f.Scan.TracksSkipped >= f.Scan.ExpectedTracks);
            if (indexed && albums.Count > 0 && albums.Count == last) return albums;
            last = albums.Count;
            if (deadline.Elapsed > timeout) throw new CheckFailed($"The scan did not end in {timeout.TotalMinutes:0} minutes ({albums.Count} albums).");
            await Task.Delay(1000, ct);
        }
    }

    private static async Task WaitForAnalysis(ICoralApi api, TimeSpan timeout, CancellationToken ct)
    {
        var deadline = Stopwatch.StartNew();
        while (true)
        {
            var status = await api.SoundAnalysis(ct);
            if (status.AnalysedTracks > 0) return;
            if (status is { Analysing: false, FailedTracks: > 0 })
                throw new CheckFailed($"Sound analysis failed for {status.FailedTracks} tracks. The log says why.");
            if (deadline.Elapsed > timeout) throw new CheckFailed($"No track was analysed in {timeout.TotalMinutes:0} minutes.");
            await Task.Delay(2000, ct);
        }
    }

    /// <summary>
    /// The app's own engine, disposed as on quitting: its event loop waits inside libmpv. Each system has its own way to
    /// fail here (Linux hung, macOS crashed, Windows lost 2 s), so it is checked in each package.
    /// </summary>
    private static async Task StopTheEngine()
    {
        for (var i = 0; i < 5; i++)
        {
            var engine = new MpvEngine();
            // Its first events have been read: the loop waits.
            await foreach (var e in engine.Events.ReadAllAsync())
                if (e is EngineEvent.Idle) break;
            var clock = Stopwatch.StartNew();
            await Task.Run(engine.Dispose);
            if (clock.Elapsed > TimeSpan.FromSeconds(1.5)) throw new CheckFailed($"The player took {clock.Elapsed.TotalSeconds:0.0} s to stop.");
        }
    }

    /// <summary>Plays <paramref name="file"/> with no audio output until its time passes 0.5 s.</summary>
    private static unsafe void PlayFile(string file, CancellationToken ct)
    {
        LibMpv.UseResolver();
        var mpv = LibMpv.Create();
        if (mpv == IntPtr.Zero) throw new CheckFailed("mpv_create failed.");
        try
        {
            LibMpv.SetOptionString(mpv, "ao", "null");
            LibMpv.SetOptionString(mpv, "vid", "no");
            var init = LibMpv.Initialize(mpv);
            if (init < 0) throw new CheckFailed($"mpv_initialize: {LibMpv.Error(init)}");
            var load = LibMpv.Command(mpv, "loadfile", file);
            if (load < 0) throw new CheckFailed($"loadfile: {LibMpv.Error(load)}");
            var deadline = Stopwatch.StartNew();
            while (deadline.Elapsed < TimeSpan.FromSeconds(30))
            {
                ct.ThrowIfCancellationRequested();
                var e = LibMpv.WaitEvent(mpv, 0.2);
                if (e->EventId == LibMpv.IdEndFile)
                {
                    var end = (LibMpv.EventEndFile*)e->Data;
                    throw new CheckFailed(end->Reason == LibMpv.EndFileReasonError
                        ? $"libmpv could not play the file: {LibMpv.Error(end->Error)}"
                        : "libmpv ended the file before 0.5 s.");
                }
                double time = 0;
                if (LibMpv.GetProperty(mpv, "time-pos", LibMpv.FormatDouble, &time) >= 0 && time > 0.5) return;
            }
            throw new CheckFailed("libmpv did not play 0.5 s in 30 s.");
        }
        finally
        {
            LibMpv.TerminateDestroy(mpv);
        }
    }
}
