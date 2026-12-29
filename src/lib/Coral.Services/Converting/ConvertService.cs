using System.IO.Enumeration;
using System.Text.RegularExpressions;
using Coral.Configuration.Models;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.EncodingModels;
using Coral.Dto.Models;
using Coral.Encoders.EncodingModels;
using Coral.Services.Delivery;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.Services.Tagging;
using LibraryPaths = Coral.Services.Tagging.LibraryPaths;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Coral.Services.Converting;

/// <summary>A file to send. Temporary: Coral made it, and it goes once it is sent.</summary>
public record ConvertedFile(string Path, bool Temporary);

/// <summary>
/// Convert: makes a track's new file for an app, which names and stores it. FFmpeg makes the audio without any tag, and the
/// tag editor's writers put in the tags and the cover. A lossy source can keep its audio: it then never goes through FFmpeg,
/// which drops other apps' data. Nothing is ever written next to a source.
/// </summary>
public partial class ConvertService(
    CoralDbContext context,
    TagEditService tags,
    ITrackDeliveryService delivery,
    ITranscoderService transcoder,
    IArtworkService artwork,
    IOptions<ServerConfiguration> config,
    ILogger<ConvertService> logger)
{
    /// <summary>What an app may fetch from a track's folder besides the music.</summary>
    private static readonly string[] OtherTypes =
        [".jpg", ".jpeg", ".png", ".gif", ".webp", ".pdf", ".txt", ".log", ".cue", ".nfo", ".m3u", ".m3u8"];

    /// <summary>An app's unfinished file, by the name every app gives it.</summary>
    [GeneratedRegex(@"\A\.coral-[0-9a-f]{32}\.part\z")]
    private static partial Regex PartName();

    // MARK: Before the start

    /// <summary>The tracks' names, tags and other files, in the order asked for.</summary>
    public async Task<List<ConvertTrackDto>> Tracks(ConvertTracksRequestDto request, CancellationToken cancellationToken)
    {
        var result = new List<ConvertTrackDto>();
        foreach (var track in await tags.Load(request.TrackIds, cancellationToken))
        {
            var codec = File.Exists(track.Path) ? await delivery.GetSourceCodec(track.Track) : null;
            var others = OtherFiles(track.Path)
                .Where(f => request.OtherFiles?.Any(pattern => FileSystemName.MatchesSimpleExpression(pattern, f)) == true).ToList();
            result.Add(new ConvertTrackDto(track.Track.Id, Path.GetFileName(track.Path),
                LibraryPaths.Steps(track.Path).Select(p => Path.GetFileName(p)).Distinct().ToList(), codec != null, codec != null && IsLossy(codec),
                SharedTagNames.Read(track.Shown(), []), others));
        }
        return result;
    }

    private static bool IsLossy(string codec) => !DeliveryResolver.LosslessCodecs.Contains(codec);

    /// <summary>The names of the pictures and texts next to a track: no links, no hidden files, no folders.</summary>
    private static IEnumerable<string> OtherFiles(string path) => new DirectoryInfo(Path.GetDirectoryName(path)!) is { Exists: true } folder
        ? folder.EnumerateFiles().Where(f => OtherTypes.Contains(f.Extension.ToLowerInvariant()) && f.LinkTarget == null && !f.Name.StartsWith('.')).Select(f => f.Name)
        : [];

    /// <summary>The full path of one of a track's <see cref="OtherFiles"/>; null for any other name.</summary>
    public async Task<string?> OtherFile(Guid trackId, string name, CancellationToken cancellationToken) =>
        await PathOf(trackId, cancellationToken) is { } path && OtherFiles(path).Contains(name) ? Path.Combine(Path.GetDirectoryName(path)!, name) : null;

    /// <summary>
    /// Whether an app's unfinished file is in the track's folder, or in one its link leads to: the app then writes into that
    /// folder, by whatever path it knows it. Null when Coral can't say.
    /// </summary>
    public async Task<bool?> IsBeside(Guid trackId, string part, CancellationToken cancellationToken)
    {
        if (!PartName().IsMatch(part) || await PathOf(trackId, cancellationToken) is not { } path)
            return null;
        var folders = LibraryPaths.Steps(path).Select(p => Path.GetDirectoryName(p)!).ToList();
        return folders.Any(f => File.Exists(Path.Combine(f, part))) ? true : folders.All(Directory.Exists) ? false : null;
    }

    private Task<string?> PathOf(Guid trackId, CancellationToken cancellationToken) =>
        context.Tracks.Where(t => t.Id == trackId).Select(t => (string?)t.AudioFile.FilePath).SingleOrDefaultAsync(cancellationToken);

    // MARK: One file

    /// <summary>What is wrong with the options, or null.</summary>
    public static string? Problem(ConvertOptionsDto o) => o switch
    {
        { Vbr: < 0 or > 9 } => "The VBR level is 0 to 9.",
        { Bitrate: < DeliveryResolver.MinAacBitrate or > DeliveryResolver.MaxAacBitrate } =>
            $"The bitrate is {DeliveryResolver.MinAacBitrate} to {DeliveryResolver.MaxAacBitrate} kbps.",
        { Format: ConvertFormat.Mp3, Vbr: null, Bitrate: null } => "MP3 needs a VBR level or a bitrate.",
        { Format: ConvertFormat.Aac, Bitrate: null } => "AAC needs a bitrate.",
        { Bits: not (null or 16 or 24) } => "The bit depth is 16 or 24.",
        { Id3: not (3 or 4) } => "The ID3 version is 3 or 4.",
        _ => null,
    };

    /// <summary>The track's new file, or null when Coral has no such track or can't read it.</summary>
    /// <exception cref="Coral.Encoders.EncoderUnavailableException">No program on the server makes the format.</exception>
    public async Task<ConvertedFile?> Make(Guid trackId, ConvertOptionsDto options, CancellationToken cancellationToken)
    {
        if ((await tags.Load([trackId], cancellationToken)).SingleOrDefault() is not { } track || !File.Exists(track.Path)
            || await delivery.GetSourceCodec(track.Track) is not { } codec)
            return null;
        var id = Guid.NewGuid();
        return options.CopyLossy && IsLossy(codec)
            ? await Copy(track, options, id)
            : await Encode(track, codec, options, id, cancellationToken);
    }

    private async Task<ConvertedFile> Encode(EditedTrack track, string codec, ConvertOptionsDto options, Guid id, CancellationToken cancellationToken)
    {
        var format = options.Format switch
        {
            ConvertFormat.Mp3 => OutputFormat.MP3,
            ConvertFormat.Aiff => OutputFormat.AIFF,
            ConvertFormat.Wav => OutputFormat.WAV,
            ConvertFormat.Flac => OutputFormat.FLAC,
            ConvertFormat.Alac => OutputFormat.ALAC,
            _ => OutputFormat.AAC,
        };
        var bits = options.Bits ?? await SourceBits(track, codec, cancellationToken);
        var job = await transcoder.StartJob(new TranscodingJobRequest(track.Track, codec, format, TranscodeOutput.File, Bitrate: options.Bitrate,
            Conversion: new Conversion(id, options.Vbr, bits, options.Id3)), TranscodePriority.Background, owner: id);
        try
        {
            await job.Completion.WaitAsync(cancellationToken);
            var file = Read(track.Path);
            int? id3 = options.Format is ConvertFormat.Mp3 or ConvertFormat.Aiff ? options.Id3 : options.Format == ConvertFormat.Wav ? 3 : null;
            var text = options.Tags ? SharedTagNames.For(SharedTagNames.Read(track.Shown(), file?.AppData ?? []), id3) : [];
            var cover = options.Cover ? OwnCover(track, file) ?? await AlbumCover(track) : null;
            var changes = new TagChanges(text.ToDictionary(t => t.Key, t => (string?)t.Value), cover == null ? null : new CoverChange(cover));
            return new ConvertedFile(Write(job.ResultPath, changes, id), true);
        }
        finally
        {
            await transcoder.Release(job.Id, id);
            // A cancelled job ends a moment later; then there is nothing left to write the file again
            await job.Completion.ContinueWith(_ => File.Delete(job.ResultPath), CancellationToken.None);
        }
    }

    /// <summary>16 or 24, whichever holds all of the source. A lossy source has no depth of its own: 16.</summary>
    private static async Task<int> SourceBits(EditedTrack track, string codec, CancellationToken cancellationToken)
    {
        if (IsLossy(codec))
            return 16;
        // DSD's 1 bit at a very high rate holds more than 16 bits do
        if (codec == "dsd")
            return 24;
        if (track.Track.AudioFile.AudioMetadata.BitDepth is { } stored)
            return stored > 16 ? 24 : 16;
        // The scan has none for some types. When ffprobe has none either, 24 loses nothing
        var stream = (await Ffprobe.GetAudioMetadata(track.Path, cancellationToken: cancellationToken))?.Streams.FirstOrDefault(s => s.CodecType == "audio");
        var depth = int.TryParse(stream?.BitsPerRawSample, out var raw) ? raw : stream?.BitsPerSample;
        return depth is > 0 and <= 16 ? 16 : 24;
    }

    /// <summary>
    /// The source's audio byte for byte, and every tag nobody changes. Only the switches and what Coral itself knows are
    /// written: tags changed only in Coral, and the album's cover when the file has none. Without a change, or when Coral can't
    /// write the file's tag, it is the source as it is.
    /// </summary>
    private async Task<ConvertedFile> Copy(EditedTrack track, ConvertOptionsDto options, Guid id)
    {
        if (Read(track.Path) is not { } file)
            return new ConvertedFile(track.Path, false);
        var text = options.Tags
            ? track.Overrides.Where(o => o.Key != TagKeys.Cover).ToDictionary(o => o.Key, o => o.Value.Value)
            : file.Tags.ToDictionary(t => t.Key, _ => (string?)null);
        var own = CoverPlace.In(file.Pictures);
        var cover = options.Cover ? OwnCover(track, file) ?? await AlbumCover(track) : null;
        var changes = new TagChanges(text, cover == own ? null : new CoverChange(cover));
        if (changes is { Tags.Count: 0, Cover: null })
            return new ConvertedFile(track.Path, false);
        try
        {
            return new ConvertedFile(Write(track.Path, changes, id), true);
        }
        catch (Exception e) when (e is UnsupportedTagFormatException or InvalidDataException or EndOfStreamException)
        {
            logger.LogInformation(e, "Copied {Path} with its tag as it is", track.Path);
            return new ConvertedFile(track.Path, false);
        }
    }

    /// <summary>The file's tag; null for a type or a form Coral doesn't write.</summary>
    private static FileTags? Read(string path)
    {
        try
        {
            return TagWriter.Read(path);
        }
        catch (Exception e) when (e is UnsupportedTagFormatException or InvalidDataException or EndOfStreamException)
        {
            return null;
        }
    }

    /// <summary>Writes the file with the changes into the transcode directory.</summary>
    private string Write(string path, TagChanges changes, Guid id)
    {
        var format = TagFormats.For(path)!;
        var directory = config.Value.Paths.TranscodeDirectory;
        var target = Path.Combine(directory, $"{TranscoderService.ConversionPrefix}{id:N}-tags{Path.GetExtension(path)}");
        Directory.CreateDirectory(directory);
        try
        {
            using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            using var written = new FileStream(target, FileMode.CreateNew, FileAccess.Write);
            format.Write(source, written, changes with { Tags = changes.Tags.Where(t => Stores(format, t.Key, t.Value)).ToDictionary() });
            return target;
        }
        catch
        {
            File.Delete(target);
            throw;
        }
    }

    /// <summary>One value the new type can't hold (174.5 as the BPM of an M4A) must not cost the whole file.</summary>
    private bool Stores(ITagFormat format, string key, string? value)
    {
        try
        {
            return value == null || format.StoredAs(key, value) != null;
        }
        catch (TagValueException e)
        {
            logger.LogInformation("Convert leaves out {Key}: {Reason}", key, e.Message);
            return false;
        }
    }

    // MARK: Cover

    /// <summary>The cover Coral shows for the file itself: the one chosen only in Coral, else the one in it.</summary>
    private static FilePicture? OwnCover(EditedTrack track, FileTags? file)
    {
        if (track.Overrides.TryGetValue(TagKeys.Cover, out var row))
            return CoverStore.Changes(new() { [TagKeys.Cover] = row.Value }).Cover!.Picture;
        // A type Coral doesn't write (WavPack, DSF): as the scan reads it
        return file != null ? CoverPlace.In(file.Pictures)
            : AtlFile.Read(track.Path, t => AlbumArtworkSource.Picture(t)?.PictureData) is { } data ? Picture(data) : null;
    }

    private async Task<FilePicture?> AlbumCover(EditedTrack track) =>
        await artwork.GetAlbumArtwork(track.Track.AlbumId, ArtworkSize.Original) is { } path && File.Exists(path) ? Picture(await File.ReadAllBytesAsync(path)) : null;

    /// <summary>A front cover: a JPEG or a PNG as it is. A WebP becomes a JPEG, which every player reads.</summary>
    private static FilePicture Picture(byte[] data)
    {
        data = CoverStore.AsJpegOrPng(data);
        return new FilePicture(3, CoverStore.IsPng(data) ? "image/png" : "image/jpeg", "", data);
    }
}
