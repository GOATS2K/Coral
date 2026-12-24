using System.Globalization;
using System.Text.Json;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Coral.Services.RemoteControl;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.Tagging;

/// <summary>A track the editor works on: its file, music folder, and tags as Coral shows them.</summary>
public record EditedTrack(Track Track, string Path, string LibraryRoot, Dictionary<string, string> FileTags,
    Dictionary<string, TagOverride> Overrides, bool Writable, string? NotWritable)
{
    /// <summary>The tags as Coral shows them: the file's, with the Coral-only values in their place.</summary>
    public Dictionary<string, string> Shown()
    {
        var shown = new Dictionary<string, string>(FileTags);
        foreach (var (key, row) in Overrides)
        {
            if (key.StartsWith('_'))
                continue;
            if (row.Value == null)
                shown.Remove(key);
            else
                shown[key] = row.Value;
        }
        return shown;
    }
}

/// <summary>
/// The tag editor's work: reading tags, saving them into the files or only into Coral, waiting writes, renames,
/// covers and undo. Everything that changes a file runs on <see cref="TagWriteQueue"/>, one at a time.
/// </summary>
public partial class TagEditService(
    CoralDbContext context,
    TagWriter writer,
    TagWriteQueue queue,
    PlayingTracks playing,
    ILibraryRefresh refresh,
    TagUndoStore undo,
    OwnChanges own,
    ILogger<TagEditService> logger,
    TagSaveProgress? progress = null)
{
    private readonly TagSaveProgress _progress = progress ?? new TagSaveProgress();

    /// <summary>How far the user's save or rename is, or null when none runs.</summary>
    public SaveProgressDto? Progress(Guid userId) => _progress.Of(userId);

    public const string ReadOnlyReason = "This file is read-only.";
    public const string DriveGoneReason = "Coral cannot reach this file's drive.";
    public const string FormatReason = "Coral cannot write this type of file.";
    public const string ChangedReason = "This file changed since you opened it.";
    public const string CheckReason = "The check failed. The file is not changed.";
    public const string SameNameReason = "Another file has this name.";
    public const string OutsideReason = "This file is outside the music folder.";
    public const string InUseReason = "This file is in use.";
    public const string NoAccessReason = "Coral may not change files in this folder.";

    /// <summary>A waiting row's file value when the file couldn't be read: the user's value is written as it is.</summary>
    internal const string UnknownFileValue = "\u0000";
    public const string FormReason = "Coral cannot write the tags of this file.";

    // MARK: Reading

    /// <summary>The tracks with their files' tags and their Coral-only values; missing ids are left out.</summary>
    public async Task<List<EditedTrack>> Load(IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        var trackIds = ids.Distinct().ToList();
        var tracks = await context.Tracks
            .Include(t => t.AudioFile).ThenInclude(f => f.Library)
            .Where(t => trackIds.Contains(t.Id))
            .ToListAsync(cancellationToken);
        var overrides = await TagOverrideStore.ForTracks(context, trackIds, cancellationToken);
        var order = trackIds.Select((id, i) => new { id, i }).ToDictionary(x => x.id, x => x.i);
        return tracks.OrderBy(t => order[t.Id]).Select(t =>
        {
            var path = t.AudioFile.FilePath;
            var (tags, writable, reason) = ReadFile(path);
            // Reached through a link out of the music folder: nothing is written there
            if (writable && !RenamePlanner.IsInside(path, t.AudioFile.Library.LibraryPath))
                (writable, reason) = (false, OutsideReason);
            return new EditedTrack(t, path, t.AudioFile.Library.LibraryPath, tags, overrides.GetValueOrDefault(t.Id) ?? [], writable, reason);
        }).ToList();
    }

    public async Task<TrackTagsDto?> GetTags(Guid trackId, CancellationToken cancellationToken)
    {
        var track = (await Load([trackId], cancellationToken)).SingleOrDefault();
        if (track == null)
            return null;
        FileTags? file = null;
        try
        {
            file = File.Exists(track.Path) ? TagWriter.Read(track.Path) : null;
        }
        catch (Exception e) when (e is UnsupportedTagFormatException or InvalidDataException or IOException)
        {
            // Read through ATL below
        }

        var counts = file?.Tags.ToDictionary(t => t.Key, t => t.Count) ?? [];
        var tags = track.FileTags.Select(t => new TagValueDto(t.Key, t.Value, false, null, counts.GetValueOrDefault(t.Key, 1))).ToList();
        foreach (var (key, row) in track.Overrides.Where(o => !o.Key.StartsWith('_')))
        {
            var index = tags.FindIndex(t => t.Key == key);
            var value = new TagValueDto(key, row.Value, true, row.FileValue);
            if (index >= 0)
                tags[index] = value;
            else
                tags.Add(value);
        }
        var appData = file?.AppData.Select(a => new AppDataDto(a.Name, a.Data.Length)).ToList() ?? [];
        var hasCover = file != null ? FlacPicture.CoverIndexes(file.Pictures).Count > 0 : AtlPictures(track.Path);
        var folder = Path.GetRelativePath(track.LibraryRoot, Path.GetDirectoryName(track.Path)!).Replace('\\', '/');
        return new TrackTagsDto(trackId, Path.GetFileName(track.Path), folder == "." ? "" : folder,
            Path.GetExtension(track.Path).TrimStart('.').ToUpperInvariant(), track.Writable, track.NotWritable, tags, appData,
            hasCover, Stamp(track.Path));
    }

    private static bool AtlPictures(string path)
    {
        try
        {
            return File.Exists(path) && AtlFile.Read(path).EmbeddedPictures.Count > 0;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>The file's tags by key; for a type Coral doesn't write, as ATL reads them.</summary>
    private static (Dictionary<string, string> Tags, bool Writable, string? Reason) ReadFile(string path)
    {
        if (!File.Exists(path))
            return ([], false, Directory.Exists(Path.GetDirectoryName(path)) ? ChangedReason : DriveGoneReason);
        try
        {
            var read = TagWriter.Read(path);
            if (read != null)
            {
                var cannot = TagWriter.CannotWrite(path);
                return (Dictionary(read.Tags), cannot == null, cannot is { } outcome ? Reason(outcome) : null);
            }
        }
        catch (Exception e) when (e is UnsupportedTagFormatException or InvalidDataException or EndOfStreamException)
        {
            // A form Coral doesn't write: shown as ATL reads it
            return (SafeAtlView(path), false, FormReason);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Held by another program: it waits, and the others go on
            return ([], false, InUseReason);
        }
        return (SafeAtlView(path), false, TypeReason(path));
    }

    /// <summary>"M4A files can only be saved in Coral.": the types a later task writes; others can't be written.</summary>
    public static string TypeReason(string path) =>
        Path.GetExtension(path).ToLowerInvariant() switch
        {
            ".m4a" or ".mp4" or ".aac" => OnlyInCoral("M4A"),
            ".wav" => OnlyInCoral("WAV"),
            ".aif" or ".aiff" => OnlyInCoral("AIFF"),
            _ => FormatReason,
        };

    public static string OnlyInCoral(string type) => $"{type} files can only be saved in Coral.";

    private static Dictionary<string, string> SafeAtlView(string path)
    {
        try
        {
            return AtlView(path);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static Dictionary<string, string> Dictionary(IEnumerable<TagEntry> tags)
    {
        var result = new Dictionary<string, string>();
        foreach (var tag in tags)
            result.TryAdd(tag.Key, tag.Value);
        return result;
    }

    /// <summary>A file of a type Coral doesn't write, as ATL reads it, keyed as the editor names tags.</summary>
    private static Dictionary<string, string> AtlView(string path) => AtlFile.Read(path, AtlView);

    private static Dictionary<string, string> AtlView(ATL.Track t)
    {
        var tags = new Dictionary<string, string>();
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
                tags.TryAdd(key, value.Trim());
        }
        Add(TagKeys.Title, t.Title);
        Add(TagKeys.Artist, t.Artist);
        Add(TagKeys.Album, t.Album);
        Add(TagKeys.AlbumArtist, t.AlbumArtist);
        Add(TagKeys.Date, t.Year is > 0 ? t.Date is { } d && (d.Month != 1 || d.Day != 1) ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : t.Year.Value.ToString(CultureInfo.InvariantCulture) : null);
        Add(TagKeys.Genre, t.Genre);
        Add(TagKeys.Label, t.Publisher);
        Add(TagKeys.CatalogNumber, t.CatalogNumber);
        Add(TagKeys.Track, t.TrackNumberStr);
        Add(TagKeys.TrackTotal, t.TrackTotal?.ToString(CultureInfo.InvariantCulture));
        Add(TagKeys.Disc, t.DiscNumber?.ToString(CultureInfo.InvariantCulture));
        Add(TagKeys.DiscTotal, t.DiscTotal?.ToString(CultureInfo.InvariantCulture));
        Add(TagKeys.Bpm, t.BPM is > 0 ? t.BPM.Value.ToString(CultureInfo.InvariantCulture) : null);
        Add(TagKeys.Isrc, t.ISRC);
        Add(TagKeys.Comment, t.Comment);
        foreach (var (key, value) in t.AdditionalFields)
        {
            if (!AppDataDetector.IsAppData(value) && !value.Contains('\0'))
                Add(TagKeys.Normalize(key) is "initialkey" or "tkey" ? TagKeys.Key : TagKeys.Normalize(key), value);
        }
        return tags;
    }

    /// <summary>The file's state as a token: its size and time of last write.</summary>
    public static string Stamp(string path)
    {
        if (!File.Exists(path))
            return "";
        var stamp = FileStamp.Of(path);
        return $"{stamp.Length}:{stamp.LastWriteUtc.Ticks}";
    }

    private static FileStamp? ParseStamp(string? stamp)
    {
        var parts = stamp?.Split(':');
        return parts is [var length, var ticks] && long.TryParse(length, out var l) && long.TryParse(ticks, out var t)
            ? new FileStamp(l, new DateTime(t, DateTimeKind.Utc))
            : null;
    }

    // MARK: Saving

    /// <summary>Saves tags: into the files, or only into Coral. One save, one undo, a result per file.</summary>
    /// <param name="remember">False for "Save in Coral" in the not-saved dialog: it doesn't change where the next save goes.</param>
    public async Task<TagsSaveResultDto> Save(Guid userId, IReadOnlyList<TrackTagsChangeDto> changes, SaveTarget saveTo,
        CancellationToken cancellationToken, bool remember = true)
    {
        var wanted = changes.GroupBy(c => c.TrackId).Select(g => g.Last()).ToList();
        foreach (var change in wanted)
        {
            foreach (var key in change.Tags.Keys)
            {
                if (!TagKeys.IsValidName(key))
                    throw new ArgumentException($"\"{key}\" cannot be the name of a tag.");
            }
        }
        if (remember)
            await RememberSaveTo(userId, saveTo == SaveTarget.Coral ? SaveTarget.Coral : SaveTarget.Files, cancellationToken);

        var ids = wanted.Select(w => w.TrackId).ToList();
        var albums = await AlbumsOf(ids);
        try
        {
            var result = saveTo == SaveTarget.Coral
                ? await SaveInCoral(userId, wanted, cancellationToken)
                : await queue.Run(ct => SaveInFiles(userId, wanted, ct));
            await refresh.Refresh(ids, CancellationToken.None);
            return result with { AlbumMoves = await AlbumMoves(albums) };
        }
        finally
        {
            _progress.Done(userId);
        }
    }

    /// <summary>The album of each track, before a save.</summary>
    private Task<Dictionary<Guid, Guid>> AlbumsOf(IReadOnlyCollection<Guid> trackIds) =>
        context.Tracks.AsNoTracking().Where(t => trackIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.AlbumId);

    /// <summary>
    /// After a save and its scan: each album the save left without its tracks, and the album most of them are on now.
    /// An album that still exists keeps its page. The scan leaves a redirect from the old id (AlbumRedirects).
    /// </summary>
    private async Task<List<AlbumMoveDto>> AlbumMoves(Dictionary<Guid, Guid> before)
    {
        var now = await AlbumsOf(before.Keys);
        var moves = new List<AlbumMoveDto>();
        foreach (var old in before.GroupBy(b => b.Value))
        {
            var to = old.Where(t => now.ContainsKey(t.Key)).GroupBy(t => now[t.Key]).MaxBy(g => g.Count())?.Key;
            if (to is not { } target || target == old.Key)
                continue;
            if (await context.Albums.AnyAsync(a => a.Id == old.Key))
                continue;
            moves.Add(new AlbumMoveDto(old.Key, target));
        }
        return moves;
    }

    private static Dictionary<string, string?> Normalize(Dictionary<string, string?> tags) =>
        tags.ToDictionary(t => TagKeys.Normalize(t.Key), t => string.IsNullOrWhiteSpace(t.Value) ? null : t.Value.Trim());

    private async Task<TagsSaveResultDto> SaveInCoral(Guid userId, List<TrackTagsChangeDto> changes, CancellationToken cancellationToken)
    {
        var tracks = await Load(changes.Select(c => c.TrackId).ToList(), cancellationToken);
        var record = undo.Begin(userId, "tags");
        var results = new List<FileResultDto>();
        foreach (var track in tracks)
        {
            var change = Normalize(changes.First(c => c.TrackId == track.Track.Id).Tags);
            foreach (var (key, value) in change)
                SetOverride(track, key, value, pending: false, record);
            results.Add(new FileResultDto(track.Track.Id, Path.GetFileName(track.Path), FileOutcome.Saved, null, false));
        }
        await context.SaveChangesAsync(cancellationToken);
        undo.Finish(userId, record);
        return new TagsSaveResultDto(results, results.Count, true);
    }

    /// <summary>Sets a Coral-only value; one that equals the file's own value removes the row.</summary>
    private void SetOverride(EditedTrack track, string key, string? value, bool pending, UndoRecord record)
    {
        var fileValue = track.FileTags.GetValueOrDefault(key);
        track.Overrides.TryGetValue(key, out var row);
        record.Overrides.Add(row == null
            ? new UndoOverride(track.Track.Id, key, false, null, null, false)
            : new UndoOverride(track.Track.Id, key, true, row.Value, row.FileValue, row.WritePending));
        if (row == null && value == fileValue)
            return;
        if (row != null && value == (row.WritePending ? row.FileValue : fileValue) && !pending)
        {
            context.TagOverrides.Remove(row);
            track.Overrides.Remove(key);
            return;
        }
        if (row == null)
        {
            row = new TagOverride { TrackId = track.Track.Id, Key = key, FileValue = fileValue };
            context.TagOverrides.Add(row);
            track.Overrides[key] = row;
        }
        row.Value = value;
        // A second save while a write waits keeps the file's value of the first: it tells what another app changed
        row.WritePending = pending;
        if (pending && !record.Waiting.Contains(track.Track.Id))
            record.Waiting.Add(track.Track.Id);
        row.UpdatedAt = DateTime.UtcNow;
    }

    private async Task<TagsSaveResultDto> SaveInFiles(Guid userId, List<TrackTagsChangeDto> changes, CancellationToken cancellationToken)
    {
        var tracks = await Load(changes.Select(c => c.TrackId).ToList(), cancellationToken);
        var record = undo.Begin(userId, "tags");
        var results = new List<FileResultDto>();
        foreach (var track in tracks)
        {
            _progress.Set(userId, SaveKind.Tags, results.Count, tracks.Count);
            var change = changes.First(c => c.TrackId == track.Track.Id);
            var tags = Normalize(change.Tags);
            var name = Path.GetFileName(track.Path);
            if (track.NotWritable == InUseReason)
            {
                // Held by another program, so its tags can't be read now: it waits, and the user's values are
                // written whatever the file holds when it is free
                Wait(track, tags, record);
                foreach (var key in tags.Keys)
                {
                    if (track.Overrides.TryGetValue(key, out var row))
                        row.FileValue = UnknownFileValue;
                }
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
                continue;
            }
            if (!track.Writable)
            {
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved, track.NotWritable ?? FormatReason, true));
                continue;
            }
            // A file a device has open, or that waits already, is written when it is free: it counts as saved
            if (playing.IsPlaying(track.Track.Id) || track.Overrides.Values.Any(o => o.WritePending))
            {
                Wait(track, tags, record);
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
                continue;
            }

            var kept = KeepForUndo(userId, record, track);
            if (kept == null)
            {
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved, CheckReason, true));
                continue;
            }
            var written = await WriteFile(track.Path, new TagChanges(tags), ParseStamp(change.Stamp), cancellationToken);
            switch (written.Outcome)
            {
                case TagWriteOutcome.Written:
                    MarkWritten(kept);
                    // The file holds the value now: a Coral-only value of the same tag goes
                    foreach (var key in tags.Keys)
                    {
                        if (track.Overrides.Remove(key, out var row))
                        {
                            record.Overrides.Add(new UndoOverride(track.Track.Id, key, true, row.Value, row.FileValue, row.WritePending));
                            context.TagOverrides.Remove(row);
                        }
                    }
                    results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Saved, null, false));
                    break;
                case TagWriteOutcome.InUse:
                    Wait(track, tags, record);
                    results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
                    break;
                default:
                    results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved, Reason(written), true));
                    break;
            }
        }
        _progress.Set(userId, SaveKind.Tags, results.Count, tracks.Count);
        await context.SaveChangesAsync(cancellationToken);
        undo.Finish(userId, record);
        var saved = results.Count(r => r.Outcome != FileOutcome.NotSaved);
        return new TagsSaveResultDto(results, saved, saved > 0);
    }

    /// <summary>
    /// The file's whole tag and its audio's digest, kept in the save's folder and written into the record before the
    /// file is written: Undo then puts back the exact old bytes, also after a crash. Null when it can't be kept (the
    /// write then fails on the same reason).
    /// </summary>
    private UndoFile? KeepForUndo(Guid userId, UndoRecord record, EditedTrack track)
    {
        try
        {
            var snapshot = TagWriter.Snapshot(track.Path);
            if (snapshot == null)
                return null;
            var name = $"{track.Track.Id:N}-{record.Files.Count}.tag";
            File.WriteAllBytes(undo.FileIn(userId, record, name), snapshot);
            var kept = new UndoFile(track.Track.Id, track.Path, name, TagWriter.AudioDigest(track.Path));
            record.Files.Add(kept);
            undo.Save(userId, record);
            return kept;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UnsupportedTagFormatException or InvalidDataException)
        {
            logger.LogWarning(e, "Coral could not keep the tag of {Path} for Undo", track.Path);
            return null;
        }
    }

    /// <summary>The file is written: what it is now goes into its Undo, so Undo can prove it is still that.</summary>
    private void MarkWritten(UndoFile file)
    {
        file.Done = true;
        try
        {
            file.Written = FileProof.Of(file.Path, TagHash(file.Path));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UnsupportedTagFormatException or InvalidDataException)
        {
            // Without it, Undo can't prove the file is Coral's write and leaves it as it is
            logger.LogWarning(e, "Coral could not read back {Path} for Undo", file.Path);
        }
    }

    /// <summary>The SHA-256 of a file's whole tag as stored, or null for a type Coral doesn't write.</summary>
    private static string? TagHash(string path) =>
        TagWriter.Snapshot(path) is { } tag ? Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(tag)) : null;

    private void Wait(EditedTrack track, Dictionary<string, string?> tags, UndoRecord record)
    {
        foreach (var (key, value) in tags)
            SetOverride(track, key, value, pending: true, record);
    }

    /// <summary>A safe write, with the watcher told that its events for the file are Coral's own.</summary>
    private Task<TagWriteResult> WriteFile(string path, TagChanges changes, FileStamp? expected, CancellationToken cancellationToken)
    {
        own.Add(path);
        return writer.WriteAsync(path, changes, expected, cancellationToken);
    }

    /// <summary>The reason a write gives; a type Coral writes in a form it doesn't says so, not "this type".</summary>
    public static string Reason(TagWriteResult result) =>
        result.Outcome == TagWriteOutcome.FormatLeftOut && result.Detail != null ? FormReason : Reason(result.Outcome);

    public static string Reason(TagWriteOutcome outcome) => outcome switch
    {
        TagWriteOutcome.ReadOnly => ReadOnlyReason,
        TagWriteOutcome.NoAccess => NoAccessReason,
        TagWriteOutcome.DriveGone => DriveGoneReason,
        TagWriteOutcome.FormatLeftOut => FormatReason,
        TagWriteOutcome.ChangedSince => ChangedReason,
        _ => CheckReason,
    };

    /// <summary>A record for steps no undo will ever use (a waiting rename's own move).</summary>
    private static UndoRecord Scratch(string kind) => new(kind, DateTime.UtcNow, "");

    // MARK: Waiting writes

    /// <summary>
    /// Writes the files that wait, when no device has them open. A file another app changed meanwhile is read again:
    /// only the user's tags are written, and a tag the other app changed too keeps the file's value.
    /// </summary>
    public async Task WriteWaiting(IReadOnlyCollection<Guid>? trackIds, CancellationToken cancellationToken)
    {
        var pending = context.TagOverrides.Where(o => o.WritePending);
        if (trackIds != null)
            pending = pending.Where(o => trackIds.Contains(o.TrackId));
        var ids = await pending.Select(o => o.TrackId).Distinct().ToListAsync(cancellationToken);
        var renames = context.PendingRenames.AsQueryable();
        if (trackIds != null)
            renames = renames.Where(r => trackIds.Contains(r.TrackId));
        var renameIds = await renames.Select(r => r.TrackId).ToListAsync(cancellationToken);

        var written = new List<Guid>();
        foreach (var track in await Load(ids.Where(id => !playing.IsPlaying(id)).ToList(), cancellationToken))
        {
            // One file that fails never stops the others
            bool done;
            try
            {
                done = await WriteOneWaiting(track, cancellationToken);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                logger.LogWarning(e, "Coral could not write the waiting changes of {Path}; it tries again later", track.Path);
                done = false;
            }
            if (done)
                written.Add(track.Track.Id);
        }
        written.AddRange(await RenameWaiting(renameIds.Where(id => !playing.IsPlaying(id)).ToList(), cancellationToken));
        await context.SaveChangesAsync(cancellationToken);
        await refresh.Refresh(written, cancellationToken, wait: false);
    }

    /// <summary>
    /// Before a waiting write: the file's old tag and audio digest go into each save that waits for it, so its Undo
    /// puts back the exact old bytes. Null when one can't be kept: the write then waits too.
    /// </summary>
    private List<(Guid UserId, UndoRecord Record, UndoFile File)>? KeepWaitingForUndo(EditedTrack track)
    {
        var kept = new List<(Guid, UndoRecord, UndoFile)>();
        foreach (var (userId, record) in undo.All().Where(r => r.Record.Waiting.Contains(track.Track.Id)).ToList())
        {
            // A try that didn't write leaves its kept tag; the file may have changed since, so it is kept again
            record.Files.RemoveAll(f => f.TrackId == track.Track.Id && !f.Done);
            if (KeepForUndo(userId, record, track) is not { } file)
                return null;
            kept.Add((userId, record, file));
        }
        return kept;
    }

    private void WrittenForUndo(List<(Guid UserId, UndoRecord Record, UndoFile File)> kept)
    {
        foreach (var (userId, record, file) in kept)
        {
            MarkWritten(file);
            undo.Save(userId, record);
        }
    }

    private async Task<bool> WriteOneWaiting(EditedTrack track, CancellationToken cancellationToken)
    {
        var anything = track.Overrides.Values.Any(o => o.WritePending);
        var kept = anything ? KeepWaitingForUndo(track) : [];
        if (kept == null)
        {
            logger.LogWarning("Coral could not keep the tag of {Path} for Undo; its waiting write tries again later", track.Path);
            return false;
        }
        var rows = track.Overrides.Values.Where(o => o.WritePending && o.Key != CoverKey).ToList();
        var changes = new Dictionary<string, string?>();
        var fileWon = new List<string>();
        foreach (var row in rows)
        {
            if (row.FileValue == UnknownFileValue || track.FileTags.GetValueOrDefault(row.Key) == row.FileValue)
                changes[row.Key] = row.Value;
            else
                fileWon.Add(row.Key);
        }
        if (fileWon.Count > 0)
            logger.LogInformation("Another app changed {Tags} of {Path} while Coral's write waited; the file's values stay", string.Join(", ", fileWon), track.Path);

        var result = changes.Count == 0
            ? TagWriteResult.Written
            : await WriteFile(track.Path, new TagChanges(changes), null, cancellationToken);
        if (result.Outcome is TagWriteOutcome.InUse or TagWriteOutcome.ChangedSince)
            return false;
        if (result.Ok)
        {
            context.TagOverrides.RemoveRange(rows);
            if (changes.Count > 0)
                WrittenForUndo(kept);
        }
        else
        {
            // It can't be written any more (read-only now, a drive gone): the change stays in Coral
            logger.LogWarning("Coral could not write the waiting tags of {Path} ({Outcome}); they stay in Coral", track.Path, result.Outcome);
            foreach (var row in rows)
                row.WritePending = false;
        }

        if (track.Overrides.GetValueOrDefault(CoverKey) is { WritePending: true } cover)
        {
            var written = await WriteWaitingCover(track, cover, cancellationToken);
            if (written?.Outcome is TagWriteOutcome.InUse or TagWriteOutcome.ChangedSince)
                return true;
            if (written is { Ok: false })
                logger.LogWarning("Coral could not write the waiting cover of {Path} ({Outcome})", track.Path, written.Outcome);
            if (written is { Ok: true })
                WrittenForUndo(kept);
            context.TagOverrides.Remove(cover);
            DropPendingPicture(cover);
        }
        return true;
    }

    // MARK: Settings

    public async Task<TagEditorSettingsDto> Settings(Guid userId, CancellationToken cancellationToken)
    {
        var row = await context.TagEditorSettings.FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        return row == null
            ? new TagEditorSettingsDto(SaveTarget.Files, [], [])
            : new TagEditorSettingsDto(row.SaveTo == "coral" ? SaveTarget.Coral : SaveTarget.Files,
                JsonSerializer.Deserialize<List<string>>(row.RecentRenameTemplates) ?? [],
                JsonSerializer.Deserialize<List<string>>(row.RecentNameTemplates) ?? []);
    }

    public async Task<TagEditorSettingsDto> SaveSettings(Guid userId, TagEditorSettingsDto settings, CancellationToken cancellationToken)
    {
        var row = await SettingsRow(userId, cancellationToken);
        row.SaveTo = settings.SaveTo == SaveTarget.Coral ? "coral" : "files";
        row.RecentRenameTemplates = JsonSerializer.Serialize(Recent(settings.RecentRenameTemplates));
        row.RecentNameTemplates = JsonSerializer.Serialize(Recent(settings.RecentNameTemplates));
        await context.SaveChangesAsync(cancellationToken);
        return await Settings(userId, cancellationToken);
    }

    private const int RecentCount = 10;

    private static List<string> Recent(IEnumerable<string> templates) =>
        templates.Where(t => !string.IsNullOrWhiteSpace(t)).Distinct().Take(RecentCount).ToList();

    private async Task<TagEditorSetting> SettingsRow(Guid userId, CancellationToken cancellationToken)
    {
        var row = await context.TagEditorSettings.FirstOrDefaultAsync(s => s.UserId == userId, cancellationToken);
        if (row == null)
        {
            row = new TagEditorSetting { UserId = userId };
            context.TagEditorSettings.Add(row);
        }
        return row;
    }

    private async Task RememberSaveTo(Guid userId, SaveTarget saveTo, CancellationToken cancellationToken)
    {
        var row = await SettingsRow(userId, cancellationToken);
        row.SaveTo = saveTo == SaveTarget.Coral ? "coral" : "files";
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>A template the user used goes first in their recent ones.</summary>
    private async Task RememberTemplate(Guid userId, string template, bool rename, CancellationToken cancellationToken)
    {
        var row = await SettingsRow(userId, cancellationToken);
        var list = JsonSerializer.Deserialize<List<string>>(rename ? row.RecentRenameTemplates : row.RecentNameTemplates) ?? [];
        list.Remove(template);
        list.Insert(0, template);
        var json = JsonSerializer.Serialize(Recent(list));
        if (rename)
            row.RecentRenameTemplates = json;
        else
            row.RecentNameTemplates = json;
        await context.SaveChangesAsync(cancellationToken);
    }

    // MARK: Previews

    /// <summary>The guests and remixers Coral reads from an artist and a title, as the scan will.</summary>
    public async Task<List<CreditDto>> Credits(string? artist, string? title, CancellationToken cancellationToken)
    {
        var rules = await ArtistNameRules.Load(context, cancellationToken);
        return ArtistCredits.Parse(artist, title, rules).Select(c => new CreditDto(c.Name, c.Role.ToString())).ToList();
    }

    public async Task<FromNamesPreviewDto> FromNames(FromNamesRequestDto request, CancellationToken cancellationToken)
    {
        var cleanup = new NameCleanup((request.Replace ?? []).Select(s => new TextSwap(s.Find, s.Replace)).ToList(),
            (TagCase)(int)request.Case);
        var tracks = await Load(request.TrackIds, cancellationToken);
        var names = new List<string>();
        var files = new List<FromNamesItemDto>();
        foreach (var track in tracks)
        {
            var shown = track.Shown();
            var read = TagTemplate.Read(request.Template, new TemplateFile(shown, Path.GetFileName(track.Path)), cleanup);
            names = read.Names.ToList();
            var changes = new Dictionary<string, string?>();
            if (read.Values != null)
            {
                for (var i = 0; i < read.Names.Count; i++)
                {
                    var key = TagKeys.Normalize(read.Names[i]);
                    if (!SameValue(read.Values[i], shown.GetValueOrDefault(key) ?? ""))
                        changes[key] = read.Values[i];
                }
            }
            files.Add(new FromNamesItemDto(track.Track.Id, Path.GetFileName(track.Path), read.Values?.ToList(), changes));
        }
        return new FromNamesPreviewDto(names, files, files.Count(f => f.Values == null));
    }

    /// <summary>01 and 1 are the same number.</summary>
    private static bool SameValue(string a, string b) =>
        a == b || (int.TryParse(a, out var x) && int.TryParse(b, out var y) && x == y);

    // MARK: Undo

    /// <summary>
    /// Puts back a file's old tag, only while the file is exactly what the save wrote: its size and time, its tag's
    /// hash and its audio's digest. Anything else belongs to somebody else: it stays, with "This file changed since.".
    /// </summary>
    private async Task<FileResultDto> RestoreFile(Guid userId, UndoRecord record, UndoFile file, CancellationToken cancellationToken)
    {
        var name = Path.GetFileName(file.Path);
        FileResultDto Changed() => new(file.TrackId, name, FileOutcome.NotSaved, ChangedSinceSave, false);
        var track = await context.Tracks.Include(t => t.AudioFile).FirstOrDefaultAsync(t => t.Id == file.TrackId, cancellationToken);
        if (track == null || track.AudioFile.FilePath != file.Path || !File.Exists(file.Path))
            return Changed();
        var kept = undo.FileIn(userId, record, file.Snapshot);
        if (!File.Exists(kept))
            return Changed();
        try
        {
            var snapshot = await File.ReadAllBytesAsync(kept, cancellationToken);
            // Never written (cut off before its swap): the file still has its old tag
            if (TagWriter.Snapshot(file.Path) is { } now && now.AsSpan().SequenceEqual(snapshot))
                return new FileResultDto(file.TrackId, name, FileOutcome.Saved, null, false);
            if (file.Written is not { } written || !written.SameAs(file.Path) || TagHash(file.Path) != written.TagHash
                || TagWriter.AudioDigest(file.Path) != file.AudioDigest)
                return Changed();
            own.Add(file.Path);
            var result = await writer.RestoreAsync(file.Path, snapshot, new FileStamp(written.Length, written.LastWriteUtc), cancellationToken);
            return result.Ok ? new FileResultDto(file.TrackId, name, FileOutcome.Saved, null, false)
                : new FileResultDto(file.TrackId, name, FileOutcome.NotSaved, result.Outcome switch
                {
                    TagWriteOutcome.InUse => InUseReason,
                    TagWriteOutcome.ChangedSince => ChangedSinceSave,
                    _ => Reason(result),
                }, false);
        }
        catch (IOException e) when (TagWriter.IsInUse(e))
        {
            return new FileResultDto(file.TrackId, name, FileOutcome.NotSaved, InUseReason, false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or UnsupportedTagFormatException or InvalidDataException)
        {
            logger.LogWarning(e, "Coral could not undo the save of {Path}", file.Path);
            return Changed();
        }
    }

    /// <summary>Takes back the user's last save. A file changed since is left as it is.</summary>
    public async Task<TagsSaveResultDto?> Undo(Guid userId, CancellationToken cancellationToken)
    {
        var record = undo.Last(userId);
        if (record == null)
            return null;
        var ids = record.TrackIds();
        var albums = await AlbumsOf(ids);
        var left = new UndoRecord(record.Kind, record.At, record.Folder) { Finished = true };
        var result = await queue.Run(ct => UndoRecord(userId, record, left, ct));
        // What wasn't put back stays, with what it needs, so Undo can be tried again
        if (left.Files.Count + left.Moves.Count + left.Images.Count > 0)
            undo.Save(userId, left);
        else
            undo.Clear(userId);
        await refresh.Refresh(result.Results.Select(r => r.TrackId).Distinct().ToList(), CancellationToken.None);
        return result with { AlbumMoves = await AlbumMoves(albums) };
    }

    public const string ChangedSinceSave = "This file changed since.";

    private async Task<TagsSaveResultDto> UndoRecord(Guid userId, UndoRecord record, UndoRecord left, CancellationToken cancellationToken)
    {
        var results = new List<FileResultDto>();
        // Each file gets its old tag back, byte for byte, while it is exactly what the save wrote and still the track's
        // file. Anything else (another program wrote to it, the kept tag is gone) leaves the file as it is: never a guess.
        foreach (var file in Enumerable.Reverse(record.Files))
        {
            var restored = await RestoreFile(userId, record, file, cancellationToken);
            results.Add(restored);
            if (restored.Outcome != FileOutcome.Saved)
                left.Files.Insert(0, file);
        }

        // Coral-only rows back as they were, in reverse order (a save can touch one row twice)
        foreach (var row in Enumerable.Reverse(record.Overrides))
        {
            var current = await context.TagOverrides.FirstOrDefaultAsync(o => o.TrackId == row.TrackId && o.Key == row.Key, cancellationToken);
            if (!row.Existed)
            {
                if (current != null)
                    context.TagOverrides.Remove(current);
                continue;
            }
            if (current == null)
            {
                current = new TagOverride { TrackId = row.TrackId, Key = row.Key };
                context.TagOverrides.Add(current);
            }
            current.Value = row.Value;
            current.FileValue = row.FileValue;
            current.WritePending = row.WritePending;
            await context.SaveChangesAsync(cancellationToken);
        }
        foreach (var id in record.Overrides.Select(o => o.TrackId).Distinct().Where(id => results.All(r => r.TrackId != id)))
            results.Add(new FileResultDto(id, "", FileOutcome.Saved, null, false));

        results.AddRange(await UndoMoves(record, left, cancellationToken));
        results.AddRange(await UndoCover(userId, record, left, cancellationToken));
        await context.SaveChangesAsync(cancellationToken);
        return new TagsSaveResultDto(results, results.Count(r => r.Outcome == FileOutcome.Saved), false);
    }
}
