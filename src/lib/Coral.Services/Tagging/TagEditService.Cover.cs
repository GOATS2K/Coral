using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using SkiaSharp;

namespace Coral.Services.Tagging;

public partial class TagEditService
{
    /// <summary>A cover waiting to go into a file that was open: its key among the Coral-only rows.</summary>
    public const string CoverKey = "_cover";

    public const string NotAPicture = "This file is not a picture.";

    /// <summary>
    /// Whether "Folder" can be offered: the tracks are one album, and their folder (disc folders count as one) holds
    /// no other music, so the image can't end up on other music.
    /// </summary>
    public async Task<CoverTargetsDto> CoverTargets(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken) =>
        new(await AlbumFolder(trackIds, cancellationToken) != null);

    private async Task<string?> AlbumFolder(IReadOnlyCollection<Guid> trackIds, CancellationToken cancellationToken)
    {
        var tracks = await context.Tracks.Where(t => trackIds.Contains(t.Id))
            .Select(t => new { t.AlbumId, t.AudioFile.FilePath }).ToListAsync(cancellationToken);
        if (tracks.Count == 0 || tracks.Select(t => t.AlbumId).Distinct().Count() > 1)
            return null;
        var folders = tracks.Select(t => AlbumIdentity.AlbumDirectory(t.FilePath)).Distinct().ToList();
        if (folders.Count != 1 || !Directory.Exists(folders[0]))
            return null;
        var paths = new HashSet<string>(tracks.Select(t => t.FilePath), RenamePlanner.PathComparer);
        var music = Directory.EnumerateFiles(folders[0]).Concat(Directory.EnumerateDirectories(folders[0])
                .Where(d => AlbumIdentity.DiscFolderNumber(d) != null).SelectMany(Directory.EnumerateFiles))
            .Where(DirectoryScanner.IsAudioPath);
        return music.All(paths.Contains) ? folders[0] : null;
    }

    /// <summary>A picture made ready to save: JPEG or PNG as it is, anything else as a JPEG.</summary>
    private static NewPicture Prepare(byte[] data)
    {
        if (ArtworkImage.Unavailable != null)
            throw new InvalidOperationException(ArtworkImage.Unavailable);
        using var codec = SKCodec.Create(new MemoryStream(data));
        if (codec == null || codec.Info.Width <= 0 || !ArtworkImage.DecodesCompletely(data))
            throw new ArgumentException(NotAPicture);
        var (width, height) = (codec.Info.Width, codec.Info.Height);
        switch (codec.EncodedFormat)
        {
            case SKEncodedImageFormat.Jpeg:
                return new NewPicture(data, "image/jpeg", width, height);
            case SKEncodedImageFormat.Png:
                return new NewPicture(data, "image/png", width, height);
        }
        var temp = Path.Combine(Path.GetTempPath(), $"coral-cover-{Guid.NewGuid():N}.jpg");
        try
        {
            ArtworkImage.SaveAsJpeg(data, temp);
            return new NewPicture(File.ReadAllBytes(temp), "image/jpeg", width, height);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    /// <summary>
    /// Saves an album's cover, or removes it (<paramref name="picture"/> null). Files: every file at once. When one
    /// can't be written, the others are written only when the album can't split by it (each has an album tag, see
    /// LooseFiles); else none is, and the result offers the whole cover as Only Coral.
    /// </summary>
    public async Task<TagsSaveResultDto> SaveCover(Guid userId, IReadOnlyList<Guid> trackIds, byte[]? picture, SaveTarget saveTo,
        CancellationToken cancellationToken)
    {
        var prepared = picture == null ? null : Prepare(picture);
        var result = await queue.Run(ct => saveTo switch
        {
            SaveTarget.Folder => CoverInFolder(userId, trackIds, prepared, ct),
            SaveTarget.Coral => CoverInCoral(userId, trackIds, prepared, ct),
            _ => CoverInFiles(userId, trackIds, prepared, ct),
        });
        await refresh.Refresh(trackIds.ToList(), cancellationToken);
        return result;
    }

    private async Task<TagsSaveResultDto> CoverInFiles(Guid userId, IReadOnlyList<Guid> trackIds, NewPicture? picture, CancellationToken cancellationToken)
    {
        var tracks = await Load(trackIds, cancellationToken);
        var cover = new CoverChange(picture);
        var blocked = tracks.Where(t => !t.Writable).ToList();
        if (blocked.Count > 0 && !tracks.All(t => t.Track.OwnAlbumTagged == true))
        {
            var refused = blocked.Select(t => new FileResultDto(t.Track.Id, Path.GetFileName(t.Path), FileOutcome.NotSaved, t.NotWritable ?? FormatReason, true)).ToList();
            return new TagsSaveResultDto(refused, 0, false);
        }

        var record = NewRecord("cover");
        var folder = undo.NewPictureFolder(userId);
        var results = blocked.Select(t => new FileResultDto(t.Track.Id, Path.GetFileName(t.Path), FileOutcome.NotSaved, t.NotWritable ?? FormatReason, true)).ToList();
        foreach (var track in tracks.Except(blocked))
        {
            var name = Path.GetFileName(track.Path);
            if (playing.IsPlaying(track.Track.Id))
            {
                WaitCover(track, picture, record);
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
                continue;
            }
            var saved = SaveOldPictures(track, folder);
            var written = await WriteFile(track.Path, new TagChanges(new Dictionary<string, string?>(), cover), null, cancellationToken);
            if (written.Ok)
            {
                record.Pictures.Add(new UndoPictures(track.Track.Id, track.Path, saved, FileStamp.Of(track.Path)));
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Saved, null, false));
            }
            else if (written.Outcome == TagWriteOutcome.InUse)
            {
                WaitCover(track, picture, record);
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
            }
            else
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved, Reason(written.Outcome), true));
        }
        await ClearCoralCover(trackIds, record, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        undo.Save(userId, record);
        var count = results.Count(r => r.Outcome != FileOutcome.NotSaved);
        return new TagsSaveResultDto(results, count, count > 0);
    }

    /// <summary>The file's cover pictures, kept for undo: data and MIME type, in a file of the undo folder.</summary>
    private static string SaveOldPictures(EditedTrack track, string folder)
    {
        var target = Path.Combine(folder, $"{track.Track.Id}.picture");
        var read = TagWriter.Read(track.Path);
        var cover = read == null ? null : FlacPicture.CoverIndexes(read.Pictures).Select(i => read.Pictures[i]).FirstOrDefault();
        if (cover == null)
            return "";
        File.WriteAllBytes(target, cover.Data);
        File.WriteAllText(target + ".mime", cover.Mime);
        return target;
    }

    private void WaitCover(EditedTrack track, NewPicture? picture, UndoRecord record)
    {
        var stored = "";
        if (picture != null)
        {
            stored = undo.NewPendingPicture(track.Track.Id);
            File.WriteAllBytes(stored, picture.Data);
            File.WriteAllText(stored + ".mime", picture.Mime);
        }
        SetOverride(track, CoverKey, stored, pending: true, record);
    }

    private async Task<TagsSaveResultDto> CoverInFolder(Guid userId, IReadOnlyList<Guid> trackIds, NewPicture? picture, CancellationToken cancellationToken)
    {
        var folder = await AlbumFolder(trackIds, cancellationToken)
                     ?? throw new ArgumentException("The tracks are not one album alone in its folder.");
        var record = NewRecord("cover");
        var undoFolder = undo.NewPictureFolder(userId);
        var old = AlbumArtworkSource.FolderImage(folder);
        if (old != null)
        {
            var kept = Path.Combine(undoFolder, "folder" + Path.GetExtension(old));
            File.Copy(old, kept);
            record = record with { FolderImage = new UndoMove(old, kept) };
        }
        string? written = null;
        if (picture != null)
        {
            var extension = picture.Mime == "image/png" ? ".png" : ".jpg";
            written = old != null && string.Equals(Path.GetExtension(old), extension, StringComparison.OrdinalIgnoreCase)
                ? old
                : Path.Combine(folder, "cover" + extension);
            var temp = written + TagWriter.TempSuffix;
            await File.WriteAllBytesAsync(temp, picture.Data, cancellationToken);
            File.Move(temp, written, overwrite: true);
            record = record with { WrittenImage = written };
        }
        if (old != null && old != written)
            File.Delete(old);
        await ClearCoralCover(trackIds, record, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        undo.Save(userId, record);
        var results = trackIds.Select(id => new FileResultDto(id, "", FileOutcome.Saved, null, false)).ToList();
        return new TagsSaveResultDto(results, results.Count, true);
    }

    /// <summary>Only Coral: the album shows the picture, no file or folder gets it, and later scans keep it.</summary>
    private async Task<TagsSaveResultDto> CoverInCoral(Guid userId, IReadOnlyList<Guid> trackIds, NewPicture? picture, CancellationToken cancellationToken)
    {
        var albums = await context.Tracks.Where(t => trackIds.Contains(t.Id)).Select(t => t.AlbumId).Distinct().ToListAsync(cancellationToken);
        var record = NewRecord("cover");
        foreach (var albumId in albums)
        {
            var album = await context.Albums.Include(a => a.Artwork).FirstAsync(a => a.Id == albumId, cancellationToken);
            if (picture == null)
            {
                // Remove: the Coral-only cover goes, and the next scan shows the files' own
                if (album.Artwork is { CoralOnly: true } artwork)
                {
                    record.Artworks.Add(new UndoArtwork(albumId, Snapshot(artwork), null));
                    context.Artworks.Remove(artwork);
                }
                continue;
            }
            var old = album.Artwork == null ? null : Snapshot(album.Artwork);
            var copy = Path.Combine(Configuration.ApplicationConfiguration.ExtractedArtwork, $"{Guid.NewGuid()}{(picture.Mime == "image/png" ? ".png" : ".jpg")}");
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            await File.WriteAllBytesAsync(copy, picture.Data, cancellationToken);
            if (album.Artwork != null)
                context.Artworks.Remove(album.Artwork);
            await context.SaveChangesAsync(cancellationToken);
            await ArtworkFor(album, copy);
            record.Artworks.Add(new UndoArtwork(albumId, old, album.Artwork?.Id));
        }
        await context.SaveChangesAsync(cancellationToken);
        undo.Save(userId, record);
        var results = trackIds.Select(id => new FileResultDto(id, "", FileOutcome.Saved, null, false)).ToList();
        return new TagsSaveResultDto(results, results.Count, true);
    }

    private static ArtworkSnapshot Snapshot(Artwork artwork) =>
        new(artwork.Paths.Select(p => new ArtworkPath { Size = p.Size, Width = p.Width, Height = p.Height, Path = p.Path }).ToList(),
            artwork.Colors, artwork.CoralOnly);

    /// <summary>Undo of a cover in Coral: the cover the save made goes, the one before comes back.</summary>
    private async Task UndoArtworks(UndoRecord record, CancellationToken cancellationToken)
    {
        foreach (var change in Enumerable.Reverse(record.Artworks))
        {
            // What the album shows now (the save's cover, or one a scan picked since) makes room for the old one
            var now = await context.Artworks.Where(a => a.AlbumId == change.AlbumId).ToListAsync(cancellationToken);
            if (change.NewArtworkId != null || change.Old != null)
                context.Artworks.RemoveRange(change.Old != null ? now : now.Where(a => a.Id == change.NewArtworkId));
            if (change.Old is { } old)
            {
                context.Artworks.Add(new Artwork
                {
                    Id = Guid.NewGuid(), AlbumId = change.AlbumId, Paths = old.Paths, Colors = old.Colors, CoralOnly = old.CoralOnly,
                    CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
                });
            }
            await context.SaveChangesAsync(cancellationToken);
        }
    }

    private async Task ArtworkFor(Album album, string picture)
    {
        var service = new ArtworkService(context, Microsoft.Extensions.Logging.Abstractions.NullLogger<ArtworkService>.Instance);
        await service.ProcessArtwork(album, picture);
        if (album.Artwork != null)
            album.Artwork.CoralOnly = true;
    }

    /// <summary>A cover saved to the files or the folder replaces a Coral-only one.</summary>
    private async Task ClearCoralCover(IReadOnlyList<Guid> trackIds, UndoRecord record, CancellationToken cancellationToken)
    {
        var albums = await context.Tracks.Where(t => trackIds.Contains(t.Id)).Select(t => t.AlbumId).Distinct().ToListAsync(cancellationToken);
        var artworks = await context.Artworks.Where(a => albums.Contains(a.AlbumId) && a.CoralOnly).ToListAsync(cancellationToken);
        record.Artworks.AddRange(artworks.Select(a => new UndoArtwork(a.AlbumId, Snapshot(a), null)));
        context.Artworks.RemoveRange(artworks);
    }

    /// <summary>Undo of a cover: each file's old pictures back, the folder's old image back.</summary>
    private async Task<List<FileResultDto>> UndoCover(UndoRecord record, CancellationToken cancellationToken)
    {
        await UndoArtworks(record, cancellationToken);
        var results = new List<FileResultDto>();
        foreach (var file in record.Pictures)
        {
            var old = file.Saved.Length > 0 && File.Exists(file.Saved)
                ? new CoverChange(new NewPicture(await File.ReadAllBytesAsync(file.Saved, cancellationToken), await File.ReadAllTextAsync(file.Saved + ".mime", cancellationToken), 0, 0))
                : CoverChange.Remove;
            var result = await WriteFile(file.Path, new TagChanges(new Dictionary<string, string?>(), old), file.After, cancellationToken);
            results.Add(new FileResultDto(file.TrackId, Path.GetFileName(file.Path), result.Ok ? FileOutcome.Saved : FileOutcome.NotSaved,
                result.Ok ? null : "This file changed since.", false));
        }
        if (record.Kind == "cover")
        {
            if (record.WrittenImage is { } written && File.Exists(written))
                File.Delete(written);
            if (record.FolderImage is { } image && File.Exists(image.To))
                File.Copy(image.To, image.From, overwrite: true);
        }
        return results;
    }

    /// <summary>A waiting cover, written when the file is free.</summary>
    private async Task<TagWriteResult> WriteWaitingCover(EditedTrack track, TagOverride row, CancellationToken cancellationToken)
    {
        var cover = string.IsNullOrEmpty(row.Value) || !File.Exists(row.Value)
            ? CoverChange.Remove
            : new CoverChange(new NewPicture(await File.ReadAllBytesAsync(row.Value, cancellationToken), await File.ReadAllTextAsync(row.Value + ".mime", cancellationToken), 0, 0));
        return await WriteFile(track.Path, new TagChanges(new Dictionary<string, string?>(), cover), null, cancellationToken);
    }
}
