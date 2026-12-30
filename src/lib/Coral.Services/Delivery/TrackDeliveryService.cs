using Coral.Services.Indexer;
using System.Collections.Concurrent;
using Coral.Dto.Mapping;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.EncodingModels;
using Coral.Dto.Models;
using Coral.Encoders;
using Coral.Encoders.EncodingModels;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;

namespace Coral.Services.Delivery;

/// <param name="Path">The file on disk.</param>
/// <param name="ContentType">Its MIME type.</param>
public record DeliveredFile(string Path, string ContentType);

/// <summary>Builds links to a track's file. Lives in the API, which knows the request's host and signs URLs.</summary>
/// <param name="ServerUrl">The server's base URL, e.g. https://coral.local:7214.</param>
/// <param name="SignFileUrl">Signs a file URL for a track.</param>
public record DeliveryLinkContext(string ServerUrl, Func<Guid, string, string> SignFileUrl);

public interface ITrackDeliveryService
{
    /// <summary>The track's codec as a token (flac, pcm, aac…), or null if ffprobe can't read it.</summary>
    Task<string?> GetSourceCodec(Track track);

    /// <summary>Starts the stream a plan describes and returns where to play it.</summary>
    /// <param name="start">Where a converted HLS stream begins, in seconds of the track. A copied one always has the whole track.</param>
    Task<StreamDto> CreateStream(Track track, DeliveryPlan plan, DeliveryOptions options, DeliveryLinkContext links, int start = 0);

    /// <summary>The file for an original-delivery plan: the stored file, or a transcode of it once it's done.</summary>
    Task<DeliveredFile> GetFile(Track track, DeliveryPlan plan);

    /// <summary>Starts an offline sync of a track, album, artist or playlist; null when it doesn't exist.</summary>
    Task<SyncJobDto?> CreateSyncJob(Guid userId, SyncJobScope scope, Guid id, DeliveryOptions options, DeliveryLinkContext links);

    /// <summary>A sync job's current state; null when it doesn't exist or belongs to another user.</summary>
    SyncJobDto? GetSyncJob(Guid userId, Guid syncJobId, DeliveryLinkContext links);

    /// <summary>A transcode's current state; null when it doesn't exist.</summary>
    TranscodeJobDto? GetTranscode(Guid transcodeId);

    /// <summary>Deletes a sync job and cancels the transcodes only it was waiting for. False when it doesn't exist or belongs to another user.</summary>
    Task<bool> CancelSyncJob(Guid userId, Guid syncJobId);
}

public class TrackDeliveryService : ITrackDeliveryService
{
    private readonly CoralDbContext _context;
    private readonly ITranscoderService _transcoderService;
    private readonly IFavoritedMappingHelper _favoritedMappingHelper;
    private readonly ISyncJobStore _syncJobs;

    // Only for files never delivered before; their codec is stored afterwards.
    private const int MaxConcurrentProbes = 4;

    public TrackDeliveryService(
        CoralDbContext context,
        ITranscoderService transcoderService,
        IFavoritedMappingHelper favoritedMappingHelper,
        ISyncJobStore syncJobs)
    {
        _context = context;
        _transcoderService = transcoderService;
        _favoritedMappingHelper = favoritedMappingHelper;
        _syncJobs = syncJobs;
    }

    public async Task<string?> GetSourceCodec(Track track)
    {
        var codec = await EnsureCodec(track.AudioFile);
        await _context.SaveChangesAsync();
        return codec;
    }

    /// <summary>The file's stored codec; probes and stores it the first time. Call SaveChanges afterwards.</summary>
    private static async Task<string?> EnsureCodec(AudioFile audioFile)
    {
        if (audioFile.Codec != null)
        {
            return audioFile.Codec;
        }

        var probe = await Ffprobe.GetAudioMetadata(audioFile.FilePath);
        var stream = probe?.Streams.FirstOrDefault(s => s.CodecType == "audio");
        if (stream == null || string.IsNullOrEmpty(stream.CodecName))
        {
            return null;
        }

        audioFile.Codec = DeliveryResolver.NormalizeCodec(stream.CodecName);
        return audioFile.Codec;
    }

    /// <summary>The transcode a plan needs, or null when the stored file is delivered as is.</summary>
    private static TranscodingJobRequest? TranscodeRequest(Track track, DeliveryPlan plan)
    {
        if (plan.Delivery == DeliveryMode.Original && !plan.Transcoded)
        {
            return null;
        }

        var format = !plan.Transcoded
            ? OutputFormat.Remux
            : plan.Codec switch
            {
                "flac" => OutputFormat.FLAC,
                "alac" => OutputFormat.ALAC,
                "aac" => OutputFormat.AAC,
                _ => throw new ArgumentException($"The server can't encode {plan.Codec}.", nameof(plan)),
            };

        return new TranscodingJobRequest(
            track,
            plan.SourceCodec,
            format,
            plan.Delivery == DeliveryMode.Original ? TranscodeOutput.File : TranscodeOutput.Hls,
            plan.Delivery == DeliveryMode.HlsTs ? HlsSegmentType.Ts : HlsSegmentType.Fmp4,
            plan.Bitrate);
    }

    public async Task<StreamDto> CreateStream(Track track, DeliveryPlan plan, DeliveryOptions options, DeliveryLinkContext links, int start = 0)
    {
        var request = TranscodeRequest(track, plan);
        if (request is { Output: TranscodeOutput.Hls } && plan.Transcoded && start > 0 && start < track.DurationInSeconds)
            request = request with { Start = start };
        // A file transcode is queued now, at playback priority, so it's under way when the client fetches the link.
        var job = request != null ? await _transcoderService.StartJob(request, TranscodePriority.Playback) : null;

        var isHls = plan.Delivery != DeliveryMode.Original;
        return new StreamDto
        {
            Link = isHls
                ? $"{links.ServerUrl}/api/stream/hls/{job!.Id}/{job.OutputFile}"
                : FileLink(track.Id, options, links),
            Delivery = DeliveryResolver.FormatDelivery(plan.Delivery),
            Container = isHls
                ? plan.Delivery == DeliveryMode.HlsTs ? "mpegts" : "fmp4"
                : FileContainer(track, plan),
            Codec = plan.Codec,
            SourceCodec = plan.SourceCodec,
            Bitrate = plan.Bitrate,
            Transcoded = plan.Transcoded,
            Start = job?.Request.Start ?? 0,
            TranscodeId = job?.Id,
        };
    }

    public async Task<DeliveredFile> GetFile(Track track, DeliveryPlan plan)
    {
        if (plan.Delivery != DeliveryMode.Original)
        {
            throw new ArgumentException("Only original delivery is served as a file.", nameof(plan));
        }

        var contentType = MimeTypeHelper.GetMimeTypeForExtension($".{FileContainer(track, plan)}");
        var request = TranscodeRequest(track, plan);
        if (request == null)
        {
            return new DeliveredFile(track.AudioFile.FilePath, contentType);
        }

        // Background: a stream already queued its file at playback priority, and sync downloads shouldn't jump the queue.
        // No owner, so the job is pinned: a client is waiting for it.
        var job = await _transcoderService.StartJob(request, TranscodePriority.Background);
        await job.Completion;
        return new DeliveredFile(job.ResultPath, contentType);
    }

    public async Task<SyncJobDto?> CreateSyncJob(Guid userId, SyncJobScope scope, Guid id, DeliveryOptions options, DeliveryLinkContext links)
    {
        if (options.Delivery != DeliveryMode.Original)
        {
            throw new ArgumentException("Sync jobs use original delivery.", nameof(options));
        }

        var trackIds = await GetTrackIds(userId, scope, id);
        if (trackIds == null)
        {
            return null;
        }

        var tracks = await _context.Tracks
            .Where(t => trackIds.Contains(t.Id))
            .Include(t => t.AudioFile).ThenInclude(f => f.AudioMetadata)
            .Include(t => t.Album)
            .ToDictionaryAsync(t => t.Id);
        var dtos = await _context.Tracks
            .Where(t => trackIds.Contains(t.Id))
            .ProjectToTrackDto()
            .ToDictionaryAsync(t => t.Id);
        await _favoritedMappingHelper.MapFavoritedToTracks(dtos.Values);

        // Files never delivered before are probed once; their codec is stored. Each AudioFile is its own entity,
        // so the parallel probes don't touch the same object; SaveChanges runs once they're all done.
        var codecs = new ConcurrentDictionary<Guid, string?>();
        await Parallel.ForEachAsync(tracks.Values,
            new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentProbes },
            async (track, _) => codecs[track.Id] = await EnsureCodec(track.AudioFile));
        await _context.SaveChangesAsync();

        var syncJobId = Guid.NewGuid();
        var syncTracks = new List<SyncJobTrack>();
        foreach (var trackId in trackIds)
        {
            if (!tracks.TryGetValue(trackId, out var track) || !dtos.TryGetValue(trackId, out var dto))
            {
                continue;
            }

            syncTracks.Add(await PrepareTrack(syncJobId, track, dto, codecs[trackId], options));
        }

        var syncJob = new SyncJob(syncJobId, userId, DateTime.UtcNow, scope, id, options, syncTracks);
        _syncJobs.Add(syncJob);
        return ToDto(syncJob, links);
    }

    public SyncJobDto? GetSyncJob(Guid userId, Guid syncJobId, DeliveryLinkContext links)
    {
        var syncJob = _syncJobs.Get(syncJobId);
        return syncJob != null && syncJob.UserId == userId ? ToDto(syncJob, links) : null;
    }

    public async Task<bool> CancelSyncJob(Guid userId, Guid syncJobId)
    {
        var syncJob = _syncJobs.Get(syncJobId);
        if (syncJob == null || syncJob.UserId != userId)
        {
            return false;
        }

        _syncJobs.Remove(syncJobId);
        foreach (var transcodeId in syncJob.Tracks.Select(t => t.TranscodeId).OfType<Guid>())
        {
            await _transcoderService.Release(transcodeId, syncJobId);
        }
        return true;
    }

    public TranscodeJobDto? GetTranscode(Guid transcodeId)
    {
        var job = _transcoderService.GetJob(transcodeId);
        if (job == null)
        {
            return null;
        }

        var isFinishedFile = job.Request.Output == TranscodeOutput.File && job.Status == TranscodeStatus.Completed;
        return new TranscodeJobDto
        {
            Id = job.Id,
            TrackId = job.Request.SourceTrack.Id,
            Format = job.Request.Format.ToString(),
            Output = job.Request.Output.ToString(),
            Bitrate = job.Request.Bitrate,
            Status = (TranscodeJobStatus)job.Status,
            Priority = job.Priority.ToString(),
            QueuePosition = _transcoderService.QueuePosition(job.Id),
            Error = job.Error,
            CreatedAt = job.CreatedAt,
            FileSizeInBytes = isFinishedFile && File.Exists(job.ResultPath) ? new FileInfo(job.ResultPath).Length : null,
        };
    }

    /// <summary>Plans a track's download and starts its transcode when it needs one.</summary>
    private async Task<SyncJobTrack> PrepareTrack(Guid syncJobId, Track track, TrackDto dto, string? sourceCodec, DeliveryOptions options)
    {
        if (sourceCodec == null)
        {
            return new SyncJobTrack(dto, track.SearchText, null, null, null, null,
                "The server can't read this track's audio.");
        }

        var resolution = DeliveryResolver.Resolve(sourceCodec, options);
        if (resolution.Plan == null)
        {
            return new SyncJobTrack(dto, track.SearchText, null, null, null, null, resolution.Error);
        }

        var plan = resolution.Plan;
        var request = TranscodeRequest(track, plan);
        Guid? transcodeId = null;
        if (request != null)
        {
            try
            {
                transcodeId = (await _transcoderService.StartJob(request, TranscodePriority.Background, syncJobId)).Id;
            }
            catch (EncoderUnavailableException ex)
            {
                // One track the server can't encode fails on its own, as an unplayable one does
                return new SyncJobTrack(dto, track.SearchText, null, null, null, null, ex.Message);
            }
        }

        var stored = request == null ? new FileInfo(track.AudioFile.FilePath) : null;
        if (stored?.Exists == false) stored = null; // Exists reads the size and the time too
        return new SyncJobTrack(dto, track.SearchText, plan, FileContainer(track, plan), transcodeId, stored, null);
    }

    private SyncJobDto ToDto(SyncJob syncJob, DeliveryLinkContext links)
    {
        var tracks = syncJob.Tracks.Select(t => ToDto(t, syncJob.Options, links)).ToList();
        var status = tracks.Any(t => t.Status is DownloadStatus.Queued or DownloadStatus.Transcoding)
            ? SyncJobStatus.Transcoding
            : tracks.Any(t => t.Status == DownloadStatus.Failed)
                ? SyncJobStatus.Failed
                : SyncJobStatus.Ready;

        return new SyncJobDto
        {
            Id = syncJob.Id,
            CreatedAt = syncJob.CreatedAt,
            Scope = syncJob.Scope,
            ScopeId = syncJob.ScopeId,
            Delivery = DeliveryResolver.FormatDelivery(syncJob.Options.Delivery),
            Quality = DeliveryResolver.FormatQuality(syncJob.Options),
            Codecs = syncJob.Options.Codecs?.Order().ToList(),
            Status = status,
            Tracks = tracks,
        };
    }

    private DownloadTrackDto ToDto(SyncJobTrack track, DeliveryOptions options, DeliveryLinkContext links)
    {
        if (track.Plan == null)
        {
            return new DownloadTrackDto
            {
                Track = track.Track,
                SearchText = track.SearchText,
                Status = DownloadStatus.Unavailable,
                Error = track.Error,
            };
        }

        var status = DownloadStatus.Ready;
        var size = track.StoredFile?.Length;
        int? queuePosition = null;
        string? error = null;
        if (track.TranscodeId != null)
        {
            var transcode = GetTranscode(track.TranscodeId.Value);
            status = transcode?.Status switch
            {
                TranscodeJobStatus.Queued => DownloadStatus.Queued,
                TranscodeJobStatus.Running => DownloadStatus.Transcoding,
                TranscodeJobStatus.Failed or TranscodeJobStatus.Cancelled => DownloadStatus.Failed,
                // Completed, or forgotten after a server restart (the link transcodes again if needed)
                _ => DownloadStatus.Ready,
            };
            size = transcode?.FileSizeInBytes;
            queuePosition = transcode?.QueuePosition;
            error = transcode?.Error;
        }

        return new DownloadTrackDto
        {
            Track = track.Track,
            SearchText = track.SearchText,
            Status = status,
            Codec = track.Plan.Codec,
            Container = track.Container,
            Transcoded = track.Plan.Transcoded,
            TranscodeId = track.TranscodeId,
            QueuePosition = queuePosition,
            FileSizeInBytes = size,
            FileName = track.StoredFile?.Name,
            FileModifiedAt = track.StoredFile?.LastWriteTimeUtc,
            Link = FileLink(track.Track.Id, options, links),
            Error = error,
        };
    }

    /// <summary>Track ids in listing order, or null when the album, artist, playlist or track doesn't exist.</summary>
    private async Task<List<Guid>?> GetTrackIds(Guid userId, SyncJobScope scope, Guid id)
    {
        switch (scope)
        {
            case SyncJobScope.Track:
                return await _context.Tracks.AnyAsync(t => t.Id == id) ? [id] : null;

            case SyncJobScope.Album:
                // An app's saved id of an album that a join emptied: the album its tracks went to
                if (await AlbumRedirects.Resolve(_context, id) is not { } albumId)
                {
                    return null;
                }
                id = albumId;
                return await _context.Tracks
                    .Where(t => t.AlbumId == id)
                    .OrderBy(t => t.SortIndex)
                    .Select(t => t.Id)
                    .ToListAsync();

            case SyncJobScope.Artist:
                if (!await _context.Artists.AnyAsync(a => a.Id == id))
                {
                    return null;
                }
                // The artist's own tracks (main artist), album by album
                return await _context.Tracks
                    .Where(t => t.Artists.Any(a => a.ArtistId == id && a.Role == ArtistRole.Main))
                    .OrderBy(t => t.Album.ReleaseDate != null ? t.Album.ReleaseDate.Substring(0, 4) : t.Album.ReleaseYear.ToString())
                    .ThenByDescending(t => t.Album.ReleaseDate!.Length)
                    .ThenBy(t => t.Album.ReleaseDate).ThenBy(t => t.Album.Name)
                    .ThenBy(t => t.AlbumId).ThenBy(t => t.SortIndex)
                    .Select(t => t.Id)
                    .ToListAsync();

            case SyncJobScope.Playlist:
                if (!await _context.Playlists.AnyAsync(p => p.Id == id && (p.UserId == null || p.UserId == userId)))
                {
                    return null;
                }
                var playlistTrackIds = await _context.PlaylistTracks
                    .Where(pt => pt.PlaylistId == id)
                    .OrderBy(pt => pt.Position)
                    .Select(pt => pt.Track.Id)   // not of the tracks that are gone
                    .ToListAsync();
                // a track can appear twice in a playlist; it downloads once
                return playlistTrackIds.Distinct().ToList();

            default:
                throw new ArgumentOutOfRangeException(nameof(scope));
        }
    }

    private static string FileLink(Guid trackId, DeliveryOptions options, DeliveryLinkContext links)
    {
        var query = $"delivery=original&quality={Uri.EscapeDataString(DeliveryResolver.FormatQuality(options))}";
        if (options.Codecs != null)
        {
            query += $"&codecs={Uri.EscapeDataString(string.Join(",", options.Codecs.Order()))}";
        }

        return links.SignFileUrl(trackId, $"{links.ServerUrl}/api/stream/tracks/{trackId}/file?{query}");
    }

    /// <summary>The file type a client receives for original delivery.</summary>
    private static string FileContainer(Track track, DeliveryPlan plan)
    {
        if (!plan.Transcoded)
        {
            return Path.GetExtension(track.AudioFile.FilePath).TrimStart('.').ToLowerInvariant();
        }

        return plan.Codec == "flac" ? "flac" : "m4a";
    }
}
