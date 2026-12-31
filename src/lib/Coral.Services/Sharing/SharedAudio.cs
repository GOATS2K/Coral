using System.IO.Compression;
using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.EncodingModels;
using Coral.Dto.Models;
using Coral.Encoders.EncodingModels;
using Coral.Services.Delivery;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Sharing;

/// <param name="Path">The stored file.</param>
/// <param name="Name">Its name in a download, from the track's number and title.</param>
public record SharedFile(string Path, string Name);

/// <param name="Stream">Where to play the track.</param>
/// <param name="Error">Why it can't be played. Both null: this link has no such track.</param>
public record SharedStreamResult(SharedStreamDto? Stream, string? Error);

/// <param name="Delivery">hls:fmp4 or hls:ts.</param>
/// <param name="Codecs">What the browser decodes.</param>
/// <param name="Quality">The visitor's streaming quality.</param>
public record SharedStreamWish(string? Delivery, string? Codecs, string? Quality);

/// <summary>
/// The only way from a link to audio. It has the one rule about what a link gives. With downloads, the visitor gets the
/// music as it is stored. Without them (a link to listen), a visitor asks for a track and the server alone picks the
/// audio: <see cref="AsStored"/> goes out as it is, and everything else is converted to AAC at 320 kbps.
/// </summary>
public class SharedAudio(CoralDbContext context, ILibraryService library, ITrackDeliveryService delivery,
    ITranscoderService transcoder, SharedStreams streams)
{
    public const int Bitrate = 320;

    private const int StartStep = 60;

    /// <summary>The codecs a link to listen gives out as stored. A codec Coral doesn't know is converted, as a lossless one.</summary>
    private static readonly HashSet<string> AsStored = ["mp3", "aac", "opus"];

    /// <summary>The rule.</summary>
    private static bool MayHave(SharedLink link, string codec) => link.Downloads || AsStored.Contains(codec);

    /// <summary>What a visitor hears of a track, as the player needs to know it.</summary>
    public static AudioFormatDto FormatFor(SharedLink link, AudioFormatDto stored) =>
        MayHave(link, stored.Codec ?? "")
            ? stored
            : stored with { Codec = "aac", BitDepth = null, Bitrate = Bitrate };

    /// <summary>The track with this key, with its file. Null: this link has no such track.</summary>
    private async Task<Track?> Track(SharedLink link, Guid key)
    {
        var ids = await context.Tracks.Where(t => t.AlbumId == link.AlbumId).Select(t => t.Id).ToListAsync();
        var id = ids.FirstOrDefault(id => SharedKeys.Of(link.Token, id) == key);
        return id == Guid.Empty ? null : await library.GetTrack(id);
    }

    /// <param name="wish">Counts only for a link with downloads.</param>
    /// <param name="start">Where the visitor starts, in seconds. A converted stream begins at the minute before it.</param>
    public async Task<SharedStreamResult> Stream(SharedLink link, Guid key, SharedStreamWish wish, int start)
    {
        if (await Track(link, key) is not { } track)
            return new SharedStreamResult(null, null);
        // The file itself is asked: since the last scan an .m4a with AAC can be one with ALAC
        if (await CodecNow(track.AudioFile.FilePath) is not { } codec)
            return new SharedStreamResult(null, "The server can't read this track's audio.");
        var resolution = link.Downloads ? AsAskedFor(codec, wish) : new DeliveryResolution(ToListen(codec), null);
        if (resolution.Plan is not { } plan)
            return new SharedStreamResult(null, resolution.Error);

        if (plan is { Codec: "aac", Transcoded: true, Bitrate: Bitrate } && Prepared(track, codec) is { } file)
        {
            // Already converted: copying it is done in a moment, and it has the whole track
            track = new Track { Id = track.Id, DurationInSeconds = track.DurationInSeconds, AudioFile = new AudioFile { FilePath = file } };
            plan = plan with { SourceCodec = "aac", Transcoded = false, Bitrate = null };
        }
        // Whole minutes: each start is a transcode of its own
        var stream = await delivery.CreateStream(track, plan, HlsOnly, NoSignedLinks, start / StartStep * StartStep);
        var streamKey = streams.Add(link.Token, stream.TranscodeId!.Value, plan.Codec);
        return new SharedStreamResult(new SharedStreamDto
        {
            Link = $"/api/shared/{link.Token}/hls/{streamKey}/{stream.Link.Split('/')[^1]}",
            Container = stream.Container, Codec = stream.Codec, Start = stream.Start,
        }, null);
    }

    /// <summary>What the server picks for a link to listen: MP3 in MPEG-TS, which every browser plays, and the rest in fMP4.</summary>
    private static DeliveryPlan ToListen(string codec) => AsStored.Contains(codec)
        ? new DeliveryPlan(codec == "mp3" ? DeliveryMode.HlsTs : DeliveryMode.HlsFmp4, codec, codec, null, Transcoded: false)
        : new DeliveryPlan(DeliveryMode.HlsFmp4, codec, "aac", Bitrate, Transcoded: true);

    /// <summary>What a visitor of a link with downloads asks for, as an app does (GET /api/stream/tracks/{trackId}).</summary>
    private static DeliveryResolution AsAskedFor(string codec, SharedStreamWish wish)
    {
        var parsed = DeliveryResolver.Parse(wish.Delivery, wish.Codecs, wish.Quality, isDownload: false);
        if (parsed.Options is not { } options)
            return new DeliveryResolution(null, parsed.Error);
        // A file's link is signed, and works for a day after the shared link is disabled
        return options.Delivery == DeliveryMode.Original
            ? new DeliveryResolution(null, "Use HLS.")
            : DeliveryResolver.Resolve(codec, options);
    }

    private static async Task<string?> CodecNow(string path) =>
        (await Ffprobe.GetAudioMetadata(path))?.Streams.FirstOrDefault(s => s.CodecType == "audio")?.CodecName is { Length: > 0 } name
            ? DeliveryResolver.NormalizeCodec(name) : null;

    /// <summary>CreateStream reads these only to sign a file's link, which never happens here.</summary>
    private static readonly DeliveryOptions HlsOnly = new(DeliveryMode.HlsFmp4, null, QualityMode.Lossless, null);

    private static readonly DeliveryLinkContext NoSignedLinks =
        new("", (_, _) => throw new InvalidOperationException("A shared album has no signed links."));

    /// <summary>
    /// The job behind a stream this link gave out. When downloads are turned off, a stream that only a link with
    /// downloads gives stops.
    /// </summary>
    public Guid? JobOf(SharedLink link, Guid key) =>
        streams.Find(link.Token, key) is { } stream && MayHave(link, stream.Codec) ? stream.JobId : null;

    /// <summary>A track's stored file for a download. Null: no such track, or a link to listen.</summary>
    public async Task<SharedFile?> File(SharedLink link, Guid key) =>
        link.Downloads && await Track(link, key) is { } track && System.IO.File.Exists(track.AudioFile.FilePath)
            ? new SharedFile(track.AudioFile.FilePath, NameOf(track.TrackNumber, track.Title, track.AudioFile.FilePath))
            : null;

    /// <summary>The album's stored files for its zip, in album order. No two have the same name. None for a link to listen.</summary>
    public async Task<List<SharedFile>> Files(SharedLink link)
    {
        if (!link.Downloads)
            return [];
        var tracks = await context.Tracks.Where(t => t.AlbumId == link.AlbumId).OrderBy(t => t.SortIndex)
            .Select(t => new { Disc = t.DiscNumber > 1 ? t.DiscNumber.Value : 1, t.TrackNumber, t.Title, t.AudioFile.FilePath }).ToListAsync();
        var discs = tracks.Select(t => t.Disc).Distinct().Count() > 1;
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var files = new List<SharedFile>();
        foreach (var t in tracks.Where(t => System.IO.File.Exists(t.FilePath)))
        {
            var folder = discs ? $"Disc {t.Disc}/" : "";
            var name = folder + NameOf(t.TrackNumber, t.Title, t.FilePath);
            for (var n = 2; !names.Add(name); n++)
                name = folder + NameOf(t.TrackNumber, $"{t.Title} ({n})", t.FilePath);
            files.Add(new SharedFile(t.FilePath, name));
        }
        return files;
    }

    private static string NameOf(int? number, string title, string path) =>
        SafeName(number > 0 ? $"{number:00} {title}" : title) + Path.GetExtension(path).ToLowerInvariant();

    /// <summary>A file name every system takes.</summary>
    public static string SafeName(string name) =>
        string.Concat(name.Select(c => char.IsControl(c) || "/\\:*?\"<>|".Contains(c) ? '_' : c)).Trim(' ', '.') is { Length: > 0 } safe ? safe : "_";

    /// <summary>Writes the zip as it is sent. Audio doesn't get smaller, so it isn't compressed.</summary>
    public static async Task WriteZip(IReadOnlyList<SharedFile> files, Stream output, CancellationToken cancellationToken)
    {
        await using var zip = await ZipArchive.CreateAsync(output, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: null, cancellationToken);
        foreach (var file in files)
        {
            await using var source = new FileStream(file.Path, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, FileOptions.Asynchronous);
            await using var entry = await zip.CreateEntry(file.Name, CompressionLevel.NoCompression).OpenAsync(cancellationToken);
            await source.CopyToAsync(entry, cancellationToken);
        }
    }

    // MARK: Files made in advance (SharedAudioWorker)

    private static TranscodingJobRequest InAdvance(Track track, string codec) =>
        new(track, codec, OutputFormat.AAC, TranscodeOutput.File, Bitrate: Bitrate, ForSharedAlbum: true);

    /// <summary>The track's finished AAC file: one a download made, or one made in advance.</summary>
    private string? Prepared(Track track, string codec) =>
        new[] { InAdvance(track, codec) with { ForSharedAlbum = false }, InAdvance(track, codec) }
            .Select(transcoder.FilePathOf).FirstOrDefault(System.IO.File.Exists);

    /// <summary>
    /// Deletes the files made in advance that no link needs, and makes the missing ones, one at a time and after all
    /// other work. A track that can't be made is tried again after Coral starts again; until then it is converted while
    /// it plays, as any track that isn't ready.
    /// </summary>
    /// <param name="failed">The files that couldn't be made. This adds to it.</param>
    /// <param name="log">Told of each one.</param>
    public async Task Prepare(HashSet<string> failed, Action<Exception, string> log, CancellationToken cancellationToken)
    {
        // Disabled ones too, while an Undo can still come
        var undo = DateTime.UtcNow - UndoTime;
        var links = await context.SharedLinks.AsNoTracking()
            .Where(l => !l.Downloads && (l.DisabledAt == null || l.DisabledAt > undo) && (l.EndsAt == null || l.EndsAt > DateTime.UtcNow))
            .ToListAsync(cancellationToken);
        var albums = links.Select(l => l.AlbumId).Distinct().ToList();
        var tracks = await context.Tracks.Include(t => t.AudioFile).ThenInclude(f => f.AudioMetadata)
            .Where(t => albums.Contains(t.AlbumId)).OrderBy(t => t.AlbumId).ThenBy(t => t.SortIndex).ToListAsync(cancellationToken);
        var needed = new Dictionary<string, TranscodingJobRequest>(StringComparer.Ordinal);
        foreach (var track in tracks.Where(t => System.IO.File.Exists(t.AudioFile.FilePath)))
            if (await delivery.GetSourceCodec(track) is { } codec && !AsStored.Contains(codec) && transcoder.FilePathOf(InAdvance(track, codec)) is { } path)
                needed[path] = InAdvance(track, codec);

        var directory = ApplicationConfiguration.TranscodeDirectory;
        foreach (var file in Directory.Exists(directory) ? Directory.GetFiles(directory, TranscoderService.SharedPrefix + "*") : [])
        {
            if (needed.ContainsKey(file)) continue;
            try
            {
                System.IO.File.Delete(file);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // Being read (Windows): the next round deletes it
                log(e, file);
            }
        }

        foreach (var (path, request) in needed)
        {
            if (failed.Contains(path) || Prepared(request.SourceTrack, request.SourceCodec) != null) continue;
            try
            {
                var job = await transcoder.StartJob(request, TranscodePriority.Background);
                await job.Completion.WaitAsync(cancellationToken);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested)
            {
                failed.Add(path);
                log(e, path);
            }
        }
    }

    /// <summary>How long after Disable the files stay. The toast with Undo is gone long before.</summary>
    public static readonly TimeSpan UndoTime = TimeSpan.FromMinutes(10);
}
