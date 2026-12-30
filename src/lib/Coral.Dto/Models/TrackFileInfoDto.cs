namespace Coral.Dto.Models;

/// <summary>A track's audio file, for Track details. The format comes with the track.</summary>
public record TrackFileInfoDto
{
    /// <summary>The file's name with its extension, without the folder.</summary>
    public required string FileName { get; init; }

    public required long SizeInBytes { get; init; }

    /// <summary>When the file on the disk was last written. Null when the file isn't there now.</summary>
    public DateTime? ModifiedAt { get; init; }

    /// <summary>
    /// The MD5 checksum of the uncompressed audio: 32 capital hex digits, from the FLAC file's header. Null for other
    /// formats, when the file has none, and when it can't be read in time.
    /// </summary>
    public string? AudioMd5 { get; init; }

    /// <summary>The full path of the file's folder on the server. Null unless the user is an admin.</summary>
    public string? Folder { get; init; }
}
