using System.Text.Json;

namespace Coral.Services.Tagging;

/// <summary>A file's tags before a save, to write back on undo; After is the file as the save left it.</summary>
public record UndoFile(Guid TrackId, string Path, Dictionary<string, string?> Old, FileStamp After);

/// <summary>A Coral-only row before a save: whether it was there, and its values.</summary>
public record UndoOverride(Guid TrackId, string Key, bool Existed, string? Value, string? FileValue, bool WritePending);

public record UndoMove(string From, string To);

/// <summary>A file's pictures before a cover save, kept as files in the undo folder.</summary>
public record UndoPictures(Guid TrackId, string Path, string Saved, FileStamp After);

/// <param name="Kind">"tags", "rename" or "cover": what the toast said.</param>
/// <param name="FolderImage">An image the cover save replaced or removed in a folder: where it was, and its copy.</param>
/// <param name="WrittenImage">The image a cover save wrote into a folder.</param>
public record UndoRecord(string Kind, DateTime At, List<UndoFile> Files, List<UndoOverride> Overrides, List<UndoMove> Moves,
    List<UndoPictures> Pictures, UndoMove? FolderImage, List<string> CreatedFolders, Guid? CoverAlbumId = null,
    string? WrittenImage = null);

/// <summary>
/// The last save of each user, for Undo. A new save replaces it; pictures a save replaced stay in the user's undo
/// folder until then.
/// </summary>
public class TagUndoStore(string directory)
{
    private string FileOf(Guid userId) => Path.Combine(directory, $"{userId}.json");

    /// <summary>A folder for the pictures of the user's next save; the last save's are removed.</summary>
    public string NewPictureFolder(Guid userId)
    {
        var folder = Path.Combine(directory, userId.ToString());
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
        Directory.CreateDirectory(folder);
        return folder;
    }

    public void Save(Guid userId, UndoRecord record)
    {
        Directory.CreateDirectory(directory);
        var temp = FileOf(userId) + ".new";
        File.WriteAllText(temp, JsonSerializer.Serialize(record));
        File.Move(temp, FileOf(userId), overwrite: true);
    }

    public UndoRecord? Last(Guid userId)
    {
        var path = FileOf(userId);
        return File.Exists(path) ? JsonSerializer.Deserialize<UndoRecord>(File.ReadAllText(path)) : null;
    }

    public void Clear(Guid userId)
    {
        if (File.Exists(FileOf(userId)))
            File.Delete(FileOf(userId));
        var folder = Path.Combine(directory, userId.ToString());
        if (Directory.Exists(folder))
            Directory.Delete(folder, recursive: true);
    }
}
