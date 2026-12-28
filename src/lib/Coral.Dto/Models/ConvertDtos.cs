namespace Coral.Dto.Models;

public enum ConvertFormat { Mp3, Aiff, Wav, Flac, Alac, Aac }

/// <param name="TrackIds">The tracks to convert.</param>
/// <param name="OtherFiles">Files to list from each track's folder ("*.jpg").</param>
public record ConvertTracksRequestDto(List<Guid> TrackIds, List<string>? OtherFiles = null);

/// <summary>What an app needs to name a track's new file.</summary>
/// <param name="FileName">The source's name, with its type.</param>
/// <param name="SourceNames">Every name its file has on the way: for a link, also the ones of what it leads to. An app must not write over them.</param>
/// <param name="Readable">False when the file is gone or can't be opened.</param>
/// <param name="Lossy">Its audio is lossy already.</param>
/// <param name="Tags">As Coral shows them, by Coral's keys.</param>
/// <param name="OtherFiles">The names of the files in its folder that were asked for.</param>
public record ConvertTrackDto(Guid TrackId, string FileName, List<string> SourceNames, bool Readable, bool Lossy, Dictionary<string, string> Tags, List<string> OtherFiles);

/// <summary>How to make a track's new file.</summary>
public record ConvertOptionsDto
{
    public required ConvertFormat Format { get; init; }
    /// <summary>MP3: the VBR level, 0 to 9. Without it, Bitrate counts.</summary>
    public int? Vbr { get; init; }
    /// <summary>MP3 and AAC, in kbps.</summary>
    public int? Bitrate { get; init; }
    /// <summary>The lossless formats: 16 or 24. Without it, as the source.</summary>
    public int? Bits { get; init; }
    /// <summary>A lossy source keeps its audio and its type.</summary>
    public bool CopyLossy { get; init; } = true;
    public bool Tags { get; init; } = true;
    public bool Cover { get; init; } = true;
    /// <summary>MP3 and AIFF: 3 for ID3v2.3, 4 for ID3v2.4. A copied file keeps its own.</summary>
    public int Id3 { get; init; } = 3;
}
