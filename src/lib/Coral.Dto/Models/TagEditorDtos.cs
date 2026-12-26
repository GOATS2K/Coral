namespace Coral.Dto.Models;

/// <summary>Where a change goes: into the files, or only into Coral.</summary>
public enum SaveTarget { Files, Coral }

/// <summary>What happened to one file: saved, saved later (it is playing or in use), or not saved.</summary>
public enum FileOutcome { Saved, Waiting, NotSaved }

/// <param name="Value">What Coral shows; null when the tag is removed only in Coral.</param>
/// <param name="CoralOnly">The value is only in Coral; <paramref name="FileValue"/> is the file's own.</param>
/// <param name="Count">How many different values the file stores for the tag (several fields, or two names): Value joins
/// them with "; ", and a save that doesn't edit the tag keeps them all as stored.</param>
public record TagValueDto(string Key, string? Value, bool CoralOnly, string? FileValue, int Count = 1);

/// <summary>Data another app keeps in the file (Serato's markers): shown, never changed.</summary>
public record AppDataDto(string Name, int Size);

/// <summary>One track's tags as the editor shows them.</summary>
/// <param name="Folder">The file's folder inside its music folder ("Artist/Album").</param>
/// <param name="Writable">Coral can write this file; else changes go only into Coral.</param>
/// <param name="Stamp">The file's state when read: a save with it refuses a file another app changed since.</param>
public record TrackTagsDto(Guid TrackId, string FileName, string Folder, string Format, bool Writable, string? NotWritable,
    List<TagValueDto> Tags, List<AppDataDto> AppData, string Stamp);

/// <summary>The tags of one track to change: a tag that isn't sent stays; null removes it.</summary>
public record TrackTagsChangeDto(Guid TrackId, Dictionary<string, string?> Tags, string? Stamp = null);

public record TagsSaveDto(Dictionary<string, string?> Tags, SaveTarget SaveTo = SaveTarget.Files, string? Stamp = null);

/// <param name="Remember">False for "Save in Coral" in the not-saved dialog: where the next save goes stays as it was.</param>
public record TagsBatchSaveDto(List<TrackTagsChangeDto> Tracks, SaveTarget SaveTo = SaveTarget.Files, bool Remember = true);

/// <param name="Reason">Why a file was not saved ("This file is read-only."), null otherwise.</param>
/// <param name="CanSaveInCoral">A file that was not saved can still get the change only in Coral.</param>
public record FileResultDto(Guid TrackId, string FileName, FileOutcome Outcome, string? Reason, bool CanSaveInCoral);

/// <param name="Saved">Files saved, counting the ones saved later.</param>
/// <param name="CanUndo">The save can be undone from the toast.</param>
public record TagsSaveResultDto(List<FileResultDto> Results, int Saved, bool CanUndo)
{
    /// <summary>Albums the save emptied, each with the album most of its tracks went to: the app goes there.</summary>
    public List<AlbumMoveDto> AlbumMoves { get; init; } = [];

    /// <summary>A cover save: "Save in Coral" for the files that failed sends it back, and joins that save.</summary>
    public string? SaveId { get; init; }
}

/// <summary>A file's new name, with its file type.</summary>
/// <param name="Folder">Where it moves, inside its music folder ("Artist/2020 - Album"). Null: it stays in its folder.</param>
public record TrackNameDto(Guid TrackId, string FileName, string? Folder = null);

public record TrackNamesDto(List<TrackNameDto> Tracks);

/// <summary>
/// Why a file can't have a name: another file has it, Windows keeps it for itself, it is too long, or its new folder is
/// on a drive that is away.
/// </summary>
public enum NameProblem { Taken, Reserved, TooLong, Unreachable }

/// <param name="Problems">The tracks whose new name can't be used.</param>
/// <param name="OldFolders">How many album folders have other files that move along; 0 when something stays in a folder that files leave.</param>
/// <param name="Folders">Asked folders that the disk spells otherwise ("moon band"), and that spelling.</param>
public record NamesCheckDto(Dictionary<Guid, NameProblem> Problems, int OldFolders, Dictionary<string, string> Folders);

/// <summary>Where a cover goes: into the files, an image in the album's folder, or only into Coral.</summary>
public enum CoverTarget { Files, Folder, Coral }

/// <param name="Folder">The album is alone in its folder, so its cover can be an image there.</param>
public record AlbumCoverDto(bool Folder);

public enum SaveKind
{
    Tags,
}

/// <summary>A save that runs: <paramref name="Done"/> of <paramref name="Total"/> files.</summary>
public record SaveProgressDto(SaveKind Kind, int Done, int Total);

/// <summary>Album <paramref name="From"/>'s tracks are now on <paramref name="To"/>; the old id leads there.</summary>
public record AlbumMoveDto(Guid From, Guid To);

public record CreditsRequestDto(string? Artist, string? Title);

/// <param name="Role">Main, Guest or Remixer.</param>
public record CreditDto(string Name, string Role);

public record TagEditorSettingsDto(SaveTarget SaveTo, List<string> RecentNameTemplates);
