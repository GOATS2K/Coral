using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

public enum DownloadScope { Track, Album, Artist, Playlist }

public enum DownloadState { None, Downloading, Downloaded }

/// <summary>What New downloads (Downloads page) is set to.</summary>
public enum DownloadQuality { Ask, Original, Aac320 }

/// <summary>One track of a download, as the server's sync job planned it.</summary>
/// <param name="Status">The server's status: Ready, Queued, Transcoding, Failed or Unavailable.</param>
/// <param name="Link">A signed link; while the track transcodes, the server holds the request until it's ready.</param>
/// <param name="SearchText">What the server's search finds the track by. Null: no answer from its server yet. Empty: the server has none.</param>
/// <param name="FileName">The library's name of the file, when it comes as it is. Null: a transcode, or a list from before this was saved.</param>
/// <param name="FileModifiedAt">When that file was last written, read before its bytes. The saved file gets this time.</param>
public sealed record DownloadEntry(SimpleTrackDto Track, string? Container = null, long? Size = null, string Status = "Queued",
    string? Link = null, string? Error = null, string? SearchText = null,
    string? FileName = null, DateTimeOffset? FileModifiedAt = null)
{
    /// <summary>
    /// The status once the file is saved: downloads.json then says what's on disk, with the file's size, which is the
    /// truth while the folder can't be read (else a restart with the drive away turns them back into downloads).
    /// </summary>
    public const string Downloaded = "Downloaded";
}

/// <summary>An album, playlist, artist or track kept on this computer.</summary>
/// <param name="Kind">"Album", "EP", "Single", "Playlist", "Artist", "Track": the Downloads row's subtitle starts with it.</param>
/// <param name="Art">Album ids for the row's art: one cover, or a playlist's mosaic. Artists show the person tile.</param>
/// <param name="Quality">"original" or "aac:320".</param>
public sealed record DownloadItem(DownloadScope Scope, Guid ScopeId, string Title, string Kind, IReadOnlyList<Guid> Art,
    string Quality, Guid? JobId, IReadOnlyList<DownloadEntry> Entries, DateTimeOffset Added)
{
    public string Key => KeyOf(Scope, ScopeId);
    public static string KeyOf(DownloadScope scope, Guid id) => $"{scope}:{id}";
}

/// <param name="Problem">Why nothing was deleted and the list is as it was; null when it is cleared.</param>
/// <param name="JobsCancelled">Ends when the server's jobs are cancelled, also one that is still being made.</param>
public sealed record ClearResult(string? Problem, Task JobsCancelled);

/// <summary>How far one download has got.</summary>
public sealed record DownloadProgress(int Done, int Total, long BytesDone, long BytesTotal, int Failed)
{
    public bool Complete => Total > 0 && Done == Total;
    public double Fraction => BytesTotal > 0 ? Math.Min(1, (double)BytesDone / BytesTotal) : Total > 0 ? (double)Done / Total : 0;
}

/// <summary>Whose downloads they are.</summary>
/// <param name="Id">The server's id of the user, the same at every address of the server. Null until the server says it
/// (a session from before owners were saved).</param>
public sealed record DownloadOwner(Guid? Id, string Name);

/// <summary>The index saved next to the session.</summary>
/// <param name="Items">The downloads, newest first.</param>
/// <param name="Deleting">Files that still have to be deleted (full paths). A start goes on with them.</param>
/// <param name="Owner">Null: nobody signed in since they were deleted, or a version before owners were saved.</param>
/// <param name="Location">The folder in use, since a Change…. Null: the one in the preferences.</param>
/// <param name="MovingFrom">Folders that still hold files to move to it. A start goes on with them.</param>
internal sealed record DownloadIndex(IReadOnlyList<DownloadItem> Items, IReadOnlyList<string>? Deleting = null, DownloadOwner? Owner = null,
    string? Location = null, IReadOnlyList<string>? MovingFrom = null);

/// <summary>The drive the downloads go to, in bytes.</summary>
public sealed record DriveSpace(long Total, long Free);
