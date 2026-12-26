namespace Coral.Dto.Models;

public enum DownloadStatus
{
    /// <summary>The file can be downloaded now.</summary>
    Ready,
    /// <summary>The server is waiting to transcode the file.</summary>
    Queued,
    /// <summary>The server is transcoding the file. The link works, but waits until the transcode is done.</summary>
    Transcoding,
    /// <summary>The transcode failed; see Error.</summary>
    Failed,
    /// <summary>The track can't be downloaded with the requested options; see Error.</summary>
    Unavailable
}

/// <summary>
/// Everything a client needs to download a track and show, search and play it offline.
/// </summary>
public record DownloadTrackDto
{
    public required TrackDto Track { get; init; }

    /// <summary>The server's search keys for the track, for offline search.</summary>
    public required string SearchText { get; init; }

    public required DownloadStatus Status { get; init; }

    /// <summary>The codec of the downloaded audio. Null when unavailable.</summary>
    public string? Codec { get; init; }

    /// <summary>The downloaded file's type: flac, m4a, mp3, wav…</summary>
    public string? Container { get; init; }

    /// <summary>Whether the server re-encodes the audio for this download.</summary>
    public bool Transcoded { get; init; }

    /// <summary>The transcode making this file, when the server re-encodes it. See /api/transcodes/{id}.</summary>
    public Guid? TranscodeId { get; init; }

    /// <summary>While Queued: the transcode's place in the server's queue, 1 being next.</summary>
    public int? QueuePosition { get; init; }

    /// <summary>The file size, once known: the stored file, or the finished transcode.</summary>
    public long? FileSizeInBytes { get; init; }

    /// <summary>The name of the file in the library, when it is delivered as it is. Null for a transcode.</summary>
    public string? FileName { get; init; }

    /// <summary>When that file was last written. Null for a transcode, and when the file isn't there.</summary>
    public DateTime? FileModifiedAt { get; init; }

    /// <summary>The download URL. Null when unavailable.</summary>
    public string? Link { get; init; }

    /// <summary>Why the track is unavailable or its transcode failed.</summary>
    public string? Error { get; init; }
}

public enum SyncJobScope
{
    Track, Album, Artist, Playlist
}

public enum SyncJobStatus
{
    /// <summary>Every available track can be downloaded now.</summary>
    Ready,
    /// <summary>Some tracks are still queued or transcoding.</summary>
    Transcoding,
    /// <summary>Nothing is left to transcode, and at least one transcode failed.</summary>
    Failed
}

/// <summary>
/// An offline sync: the tracks of a track, album, artist or playlist, prepared with one set of options.
/// </summary>
public record SyncJobDto
{
    public required Guid Id { get; init; }
    public required DateTime CreatedAt { get; init; }
    public required SyncJobScope Scope { get; init; }

    /// <summary>The id of the track, album, artist or playlist.</summary>
    public required Guid ScopeId { get; init; }

    /// <summary>Always original: downloads are single files.</summary>
    public required string Delivery { get; init; }

    /// <summary>The quality the job was made for.</summary>
    public required string Quality { get; init; }

    /// <summary>The codecs the client said it decodes, or null for any.</summary>
    public List<string>? Codecs { get; init; }

    public required SyncJobStatus Status { get; init; }
    public required List<DownloadTrackDto> Tracks { get; init; }
}

public enum TranscodeJobStatus
{
    Queued, Running, Completed, Failed,
    /// <summary>Nobody needed the output any more, or nobody was listening to the stream.</summary>
    Cancelled
}

public record TranscodeJobDto
{
    public required Guid Id { get; init; }
    public required Guid TrackId { get; init; }

    /// <summary>The encoder format: AAC, FLAC, ALAC, or Remux (copied without re-encoding).</summary>
    public required string Format { get; init; }

    /// <summary>Hls or File.</summary>
    public required string Output { get; init; }

    /// <summary>The bitrate in kbps for AAC.</summary>
    public int? Bitrate { get; init; }

    public required TranscodeJobStatus Status { get; init; }

    /// <summary>Playback (streams; served first) or Background (offline sync).</summary>
    public required string Priority { get; init; }

    /// <summary>While Queued: the place in the queue, 1 being next.</summary>
    public int? QueuePosition { get; init; }

    public string? Error { get; init; }
    public required DateTime CreatedAt { get; init; }

    /// <summary>File output: the finished file's size.</summary>
    public long? FileSizeInBytes { get; init; }
}
