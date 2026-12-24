namespace Coral.Dto.Models;

/// <summary>Where a change goes: into the files, the album's folder (a cover only), or only into Coral.</summary>
public enum SaveTarget { Files, Folder, Coral }

/// <summary>What happened to one file: saved, saved later (it is playing or in use), or not saved.</summary>
public enum FileOutcome { Saved, Waiting, NotSaved }

/// <summary>How the values read out of file names are cased.</summary>
public enum NameCase { Keep, Title, Sentence, Lower, Upper }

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
    List<TagValueDto> Tags, List<AppDataDto> AppData, bool HasCover, string Stamp);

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
}

public enum SaveKind
{
    Tags,
    Rename,
    Cover,
}

/// <summary>A save that runs: <paramref name="Done"/> of <paramref name="Total"/> files.</summary>
public record SaveProgressDto(SaveKind Kind, int Done, int Total);

/// <summary>Album <paramref name="From"/>'s tracks are now on <paramref name="To"/>; the old id leads there.</summary>
public record AlbumMoveDto(Guid From, Guid To);

public record RenameRequestDto(List<Guid> TrackIds, string Template);

/// <param name="Folder">The template's folder part, empty without "/".</param>
/// <param name="Needs">Tags outside brackets that are empty, in capitals: the file keeps its name.</param>
public record RenameItemDto(Guid TrackId, string Now, string Name, string Folder, bool Blocked, List<string> Needs,
    bool Moves, bool Changes);

/// <param name="Error">The line that refuses the whole rename, or null.</param>
/// <param name="CoverMoves">The folder's cover image moves along (every audio file of the folder moves).</param>
/// <param name="CueFiles">A folder of a file that is renamed holds a .cue file: the rename doesn't change it.</param>
public record RenamePreviewDto(List<RenameItemDto> Files, string? Error, int Count, bool CoverMoves, bool CueFiles);

public record TextSwapDto(string Find, string Replace);

public record FromNamesRequestDto(List<Guid> TrackIds, string Template, List<TextSwapDto>? Replace = null, NameCase Case = NameCase.Keep);

/// <param name="Values">The values read, in the order of Names; null when the name doesn't fit.</param>
/// <param name="Changes">The tags that would change (key → value), for PATCH /api/tracks/tags.</param>
public record FromNamesItemDto(Guid TrackId, string FileName, List<string>? Values, Dictionary<string, string?> Changes);

public record FromNamesPreviewDto(List<string> Names, List<FromNamesItemDto> Files, int Misses);

public record CreditsRequestDto(string? Artist, string? Title);

/// <param name="Role">Main, Guest or Remixer.</param>
public record CreditDto(string Name, string Role);

public record TagEditorSettingsDto(SaveTarget SaveTo, List<string> RecentRenameTemplates, List<string> RecentNameTemplates);

/// <param name="FolderOffered">The tracks are one album alone in their folder, so "Folder" can be offered.</param>
public record CoverTargetsDto(bool FolderOffered);
