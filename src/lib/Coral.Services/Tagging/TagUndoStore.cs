using System.Text.Json;

namespace Coral.Services.Tagging;

/// <summary>
/// A file before a save: its whole tag as it was (a <see cref="TagWriter.Snapshot"/>, kept in the save's folder) and the
/// digest of its audio. Undo puts the tag back, byte for byte, while the audio still matches. Done: the file was written.
/// </summary>
public record UndoFile(Guid TrackId, string Path, string Snapshot, string AudioDigest)
{
    public bool Done { get; set; }

    /// <summary>The file as the save left it. Undo changes it only while it is still exactly that.</summary>
    public FileProof? Written { get; set; }
}

/// <summary>
/// What Coral wrote or moved, to prove later that a file is still that and nobody else's: its size and time of last
/// write, and for a written file the SHA-256 of its tag (its audio has its own digest).
/// </summary>
public record FileProof(long Length, DateTime LastWriteUtc, string? TagHash = null)
{
    public static FileProof Of(string path, string? tagHash = null)
    {
        var info = new FileInfo(path);
        return new FileProof(info.Length, info.LastWriteTimeUtc, tagHash);
    }

    /// <summary>Whether the file at the path is still the one proven (the tag hash, when there is one, by the caller).</summary>
    public bool SameAs(string path)
    {
        var info = new FileInfo(path);
        return info.Exists && info.Length == Length && info.LastWriteTimeUtc == LastWriteUtc;
    }
}

/// <summary>A Coral-only row before a save: whether it was there, and its values.</summary>
public record UndoOverride(Guid TrackId, string Key, bool Existed, string? Value, string? FileValue, bool WritePending);

/// <summary>
/// A file moved by a rename (TrackId) or a cover image moved along. Done: it is at To. Moved: its size and time before
/// the move, which a move keeps: a file at either end that isn't that is somebody else's.
/// </summary>
public record UndoMove(Guid? TrackId, string From, string To)
{
    public bool Done { get; set; }
    public FileProof? Moved { get; set; }
}

/// <summary>
/// A folder image a cover save changed: the image that was there, moved into the save's folder (Kept), and the image
/// the save wrote with its digest. Undo removes only that image, and only while its digest matches.
/// </summary>
public record UndoImage(string Path, string? Kept, string? Written, string? WrittenDigest);

/// <summary>An album's cover in Coral as it was (null: none), and the one the save made (null: none).</summary>
public record UndoArtwork(Guid AlbumId, ArtworkSnapshot? Old, Guid? NewArtworkId);

/// <summary>A cover row's own values; its image files stay on disk while the row is gone, so undo can bring it back.</summary>
public record ArtworkSnapshot(List<Database.Models.ArtworkPath> Paths, string[] Colors, bool CoralOnly);

/// <summary>
/// One save of a user, written down before its first change and again after each file, so a save or rename cut off by
/// a crash has its Undo too, and a rename is finished or taken back at the next start (TagEditService.Recover).
/// </summary>
/// <param name="Kind">"tags", "rename" or "cover": what the toast said.</param>
/// <param name="Folder">The save's own folder in the undo store (a name, never a path).</param>
public record UndoRecord(string Kind, DateTime At, string Folder)
{
    /// <summary>The save ran to its end (or a start finished it): a start leaves it alone, only Undo uses it.</summary>
    public bool Finished { get; set; }

    public List<UndoFile> Files { get; init; } = [];
    public List<UndoOverride> Overrides { get; init; } = [];
    public List<UndoMove> Moves { get; init; } = [];
    public List<UndoImage> Images { get; init; } = [];
    public List<string> CreatedFolders { get; init; } = [];
    public List<UndoArtwork> Artworks { get; init; } = [];

    /// <summary>Renames that wait for their file: undo drops them, so the file keeps its name.</summary>
    public List<Guid> PendingRenames { get; init; } = [];

    /// <summary>
    /// Files whose write waits (playing, or held by another app). Their old tag is kept into <see cref="Files"/> when the
    /// waiting write runs, so Undo puts back the exact old bytes then too.
    /// </summary>
    public List<Guid> Waiting { get; init; } = [];

    /// <summary>Every track the save touched.</summary>
    public List<Guid> TrackIds() =>
        Files.Select(f => f.TrackId).Concat(Overrides.Select(o => o.TrackId)).Concat(Moves.Select(m => m.TrackId).OfType<Guid>())
            .Concat(PendingRenames).Concat(Waiting).Distinct().ToList();
}

/// <summary>
/// The last save of each user, for Undo, in the data folder: one record per user and a folder per save with the old
/// tags and images. A new save replaces it. A save older than <see cref="KeepFor"/> goes, and when the store holds more
/// than <see cref="MaxBytes"/> the oldest saves go first. Covers that wait for their file are kept apart, by id.
/// </summary>
public class TagUndoStore(string directory, string? pendingDirectory = null)
{
    public static readonly TimeSpan KeepFor = TimeSpan.FromDays(7);
    public const long MaxBytes = 2L * 1024 * 1024 * 1024;

    private readonly string _pending = pendingDirectory ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(directory))!, "tag-pending");

    private string RecordOf(Guid userId) => Path.Combine(directory, $"{userId}.json");
    private string FoldersOf(Guid userId) => Path.Combine(directory, userId.ToString());

    /// <summary>A new save: its own folder, and its record written at once (it replaces the last save's).</summary>
    public UndoRecord Begin(Guid userId, string kind)
    {
        var record = new UndoRecord(kind, DateTime.UtcNow, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(FoldersOf(userId), record.Folder));
        Save(userId, record);
        return record;
    }

    /// <summary>A file in the save's folder; the name is Coral's own (an id), never from a request.</summary>
    public string FileIn(Guid userId, UndoRecord record, string name)
    {
        if (name.IndexOfAny(['/', '\\']) >= 0 || name.Contains("..") || record.Folder.IndexOfAny(['/', '\\', '.']) >= 0)
            throw new ArgumentException("Not a name in the undo store.");
        return Path.Combine(FoldersOf(userId), record.Folder, name);
    }

    /// <summary>Writes the record, then removes the folders of the user's earlier saves.</summary>
    public void Save(Guid userId, UndoRecord record)
    {
        Directory.CreateDirectory(directory);
        var temp = RecordOf(userId) + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(record));
        File.Move(temp, RecordOf(userId), overwrite: true);
        if (Directory.Exists(FoldersOf(userId)))
        {
            foreach (var folder in Directory.EnumerateDirectories(FoldersOf(userId)).Where(f => Path.GetFileName(f) != record.Folder))
                Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The save ran to its end: written down, so a start never touches its files.</summary>
    public void Finish(Guid userId, UndoRecord record)
    {
        record.Finished = true;
        Save(userId, record);
    }

    public UndoRecord? Last(Guid userId)
    {
        var path = RecordOf(userId);
        if (!File.Exists(path))
            return null;
        var record = JsonSerializer.Deserialize<UndoRecord>(File.ReadAllText(path));
        return record == null || DateTime.UtcNow - record.At > KeepFor ? null : record;
    }

    /// <summary>Every user's last save, for the finishing at start.</summary>
    public IEnumerable<(Guid UserId, UndoRecord Record)> All()
    {
        if (!Directory.Exists(directory))
            yield break;
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var userId))
                continue;
            UndoRecord? record = null;
            try
            {
                record = JsonSerializer.Deserialize<UndoRecord>(File.ReadAllText(file));
            }
            catch (JsonException)
            {
                // A damaged record: nothing to undo
            }
            if (record != null)
                yield return (userId, record);
        }
    }

    public void Clear(Guid userId)
    {
        if (File.Exists(RecordOf(userId)))
            File.Delete(RecordOf(userId));
        if (Directory.Exists(FoldersOf(userId)))
            Directory.Delete(FoldersOf(userId), recursive: true);
    }

    /// <summary>Saves older than a week go; then the oldest, while the store holds more than 2 GB.</summary>
    public void Prune()
    {
        if (!Directory.Exists(directory))
            return;
        var saves = All().Select(x => new { x.UserId, x.Record, Bytes = Size(Path.Combine(FoldersOf(x.UserId), x.Record.Folder)) })
            .OrderBy(x => x.Record.At).ToList();
        var total = saves.Sum(x => x.Bytes);
        foreach (var save in saves)
        {
            if (DateTime.UtcNow - save.Record.At <= KeepFor && total <= MaxBytes)
                break;
            Clear(save.UserId);
            total -= save.Bytes;
        }
    }

    private static long Size(string folder) =>
        Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length) : 0;

    /// <summary>Where a cover that waits for its file is kept, by its id: outside the save folders, which a new save clears.</summary>
    public string PendingPicture(Guid id)
    {
        Directory.CreateDirectory(_pending);
        return Path.Combine(_pending, $"{id:N}.picture");
    }
}
