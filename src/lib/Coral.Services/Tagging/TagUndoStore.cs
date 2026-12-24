using System.Text.Json;

namespace Coral.Services.Tagging;

/// <summary>What a step of an operation is.</summary>
public enum TagStepKind
{
    /// <summary>The file at Path gets the bytes of its copy at Target, in one rename.</summary>
    Swap,
    /// <summary>The file at Path goes to Target (a rename, a cover into the store, a new cover from its copy into place).</summary>
    Move,
}

public enum TagStepState
{
    /// <summary>Written down, not done: the file is as it was.</summary>
    Planned,
    /// <summary>A swap's copy is made and checked, and its proof written down.</summary>
    Ready,
    Done,
}

/// <summary>
/// One change to one file, written down before it is made (<see cref="TagSteps"/>). Old: the file at Path before the
/// step. New: the file the step leaves (a swap's copy, with its tag hash; a moved file, whose size and time a move keeps).
/// </summary>
public record TagStep
{
    public required TagStepKind Kind { get; init; }
    public required string Path { get; init; }
    public required string Target { get; set; }
    public Guid? TrackId { get; init; }
    public TagStepState State { get; set; }
    public FileProof? Old { get; set; }
    public FileProof? New { get; set; }

    /// <summary>A swap: the file's old tag, in the operation's folder (a name, never a path), for Undo.</summary>
    public string? KeptTag { get; init; }

    /// <summary>A swap: the digest of the file's audio, which the swap keeps.</summary>
    public string? AudioDigest { get; init; }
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

/// <summary>An album's cover in Coral as it was (null: none), and the one the save made (null: none).</summary>
public record UndoArtwork(Guid AlbumId, ArtworkSnapshot? Old, Guid? NewArtworkId);

/// <summary>A cover row's own values; its image files stay on disk while the row is gone, so undo can bring it back.</summary>
public record ArtworkSnapshot(List<Database.Models.ArtworkPath> Paths, string[] Colors, bool CoralOnly);

/// <summary>
/// One save, Undo or Remove of a user: its steps, written down before each is made, and what it changed in the
/// database. A start finishes or takes back every operation that isn't finished (TagEditService.Recover), by what
/// is on the disk. An Undo is an operation of its own: the done steps of the save, reversed, in the save's folder.
/// </summary>
/// <param name="Kind">"tags", "rename" or "cover": what the toast said.</param>
/// <param name="Folder">The operation's own folder in the undo store (a name, never a path).</param>
public record TagOperation(string Kind, DateTime At, string Folder)
{
    public List<TagStep> Steps { get; init; } = [];
    public List<UndoOverride> Overrides { get; init; } = [];
    public List<UndoArtwork> Artworks { get; init; } = [];
    public List<string> CreatedFolders { get; init; } = [];

    /// <summary>Renames that wait for their file: undo drops them, so the file keeps its name.</summary>
    public List<Guid> PendingRenames { get; init; } = [];

    /// <summary>Files whose write waits (playing, or held by another app): their swap joins this operation later.</summary>
    public List<Guid> Waiting { get; init; } = [];

    /// <summary>Its last step is done or taken back: a start leaves it alone.</summary>
    public bool Finished { get; set; }

    /// <summary>The Undo of a save: pressed again, it tries its steps that aren't done.</summary>
    public bool IsUndo { get; init; }

    /// <summary>An Undo whose database part (Coral-only rows, covers in Coral, waiting renames) is back.</summary>
    public bool DatabaseUndone { get; set; }

    /// <summary>Every track the operation touched.</summary>
    public List<Guid> TrackIds() =>
        Steps.Select(s => s.TrackId).OfType<Guid>().Concat(Overrides.Select(o => o.TrackId)).Concat(PendingRenames).Concat(Waiting)
            .Distinct().ToList();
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
    public TagOperation Begin(Guid userId, string kind)
    {
        var record = new TagOperation(kind, DateTime.UtcNow, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(FoldersOf(userId), record.Folder));
        Save(userId, record);
        return record;
    }

    /// <summary>Whether a path is in the store (an operation's folder), where Undo may move files from and to.</summary>
    public bool Contains(string path) =>
        Path.GetFullPath(path).StartsWith(Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar, StringComparison.Ordinal);

    /// <summary>A file in the save's folder; the name is Coral's own (an id), never from a request.</summary>
    public string FileIn(Guid userId, TagOperation record, string name)
    {
        if (name.IndexOfAny(['/', '\\']) >= 0 || name.Contains("..") || record.Folder.IndexOfAny(['/', '\\', '.']) >= 0)
            throw new ArgumentException("Not a name in the undo store.");
        return Path.Combine(FoldersOf(userId), record.Folder, name);
    }

    /// <summary>Writes the record, then removes the folders of the user's earlier saves.</summary>
    public void Save(Guid userId, TagOperation record)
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
    public void Finish(Guid userId, TagOperation record)
    {
        record.Finished = true;
        Save(userId, record);
    }

    public TagOperation? Last(Guid userId)
    {
        var path = RecordOf(userId);
        if (!File.Exists(path))
            return null;
        var record = JsonSerializer.Deserialize<TagOperation>(File.ReadAllText(path));
        return record == null || DateTime.UtcNow - record.At > KeepFor ? null : record;
    }

    /// <summary>Every user's last save, for the finishing at start.</summary>
    public IEnumerable<(Guid UserId, TagOperation Record)> All()
    {
        if (!Directory.Exists(directory))
            yield break;
        foreach (var file in Directory.EnumerateFiles(directory, "*.json"))
        {
            if (!Guid.TryParse(Path.GetFileNameWithoutExtension(file), out var userId))
                continue;
            TagOperation? record = null;
            try
            {
                record = JsonSerializer.Deserialize<TagOperation>(File.ReadAllText(file));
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
