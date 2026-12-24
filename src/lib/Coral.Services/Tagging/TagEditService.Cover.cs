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
    public const string TooLarge = "This picture is too large.";

    /// <summary>50 megapixels: a bigger picture is refused before it is decoded (decoded, it would take 200 MB).</summary>
    public const long MaxPixels = 50_000_000;

    private static NewPicture Prepare(byte[] data)
    {
        if (ArtworkImage.Unavailable != null)
            throw new InvalidOperationException(ArtworkImage.Unavailable);
        using var codec = SKCodec.Create(new MemoryStream(data));
        if (codec == null || codec.Info.Width <= 0)
            throw new ArgumentException(NotAPicture);
        // The size is in the picture's head: a huge one is refused before it is decoded
        if ((long)codec.Info.Width * codec.Info.Height > MaxPixels)
            throw new ArgumentException(TooLarge);
        if (!ArtworkImage.DecodesCompletely(data))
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
        try
        {
            var result = await queue.Run(ct => saveTo switch
            {
                SaveTarget.Folder => CoverInFolder(userId, trackIds, prepared, ct),
                SaveTarget.Coral => CoverInCoral(userId, trackIds, prepared, ct),
                _ => CoverInFiles(userId, trackIds, prepared, ct),
            });
            await refresh.Refresh(trackIds.ToList(), CancellationToken.None);
            return result;
        }
        finally
        {
            _progress.Done(userId);
        }
    }

    private async Task<TagsSaveResultDto> CoverInFiles(Guid userId, IReadOnlyList<Guid> trackIds, NewPicture? picture, CancellationToken cancellationToken)
    {
        var tracks = await Load(trackIds, cancellationToken);
        var cover = new CoverChange(picture);
        // A file another program holds open isn't blocked: it counts as saved and is written when it is free
        var blocked = tracks.Where(t => !t.Writable && t.NotWritable != InUseReason).ToList();
        if (blocked.Count > 0 && !tracks.All(t => t.Track.OwnAlbumTagged == true))
        {
            var refused = blocked.Select(t => new FileResultDto(t.Track.Id, Path.GetFileName(t.Path), FileOutcome.NotSaved, t.NotWritable ?? FormatReason, true)).ToList();
            return new TagsSaveResultDto(refused, 0, false);
        }

        var record = undo.Begin(userId, "cover");
        var results = blocked.Select(t => new FileResultDto(t.Track.Id, Path.GetFileName(t.Path), FileOutcome.NotSaved, t.NotWritable ?? FormatReason, true)).ToList();
        var writing = tracks.Except(blocked).ToList();
        foreach (var track in writing)
        {
            _progress.Set(userId, SaveKind.Cover, results.Count - blocked.Count, writing.Count);
            var name = Path.GetFileName(track.Path);
            if (playing.IsPlaying(track.Track.Id) || track.NotWritable == InUseReason)
            {
                WaitCover(track, picture, record);
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
                continue;
            }
            // The whole old tag, pictures and all, is kept: Undo gives back every picture as it was
            var kept = KeepForUndo(userId, record, track);
            if (kept == null)
            {
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved, CheckReason, true));
                continue;
            }
            var written = await WriteFile(track.Path, new TagChanges(new Dictionary<string, string?>(), cover), null, cancellationToken);
            if (written.Ok)
            {
                MarkWritten(kept);
                undo.Save(userId, record);
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Saved, null, false));
            }
            else if (written.Outcome == TagWriteOutcome.InUse)
            {
                WaitCover(track, picture, record);
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.Waiting, null, false));
            }
            else
                results.Add(new FileResultDto(track.Track.Id, name, FileOutcome.NotSaved, Reason(written), true));
        }
        await ClearCoralCover(trackIds, record, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        undo.Finish(userId, record);
        var count = results.Count(r => r.Outcome != FileOutcome.NotSaved);
        return new TagsSaveResultDto(results, count, count > 0);
    }

    /// <summary>
    /// A cover for a file that waits: kept under an id of Coral's own (the row holds the id, never a path), with its
    /// MIME type in the first line of a second file. An empty value removes the cover.
    /// </summary>
    private void WaitCover(EditedTrack track, NewPicture? picture, UndoRecord record)
    {
        var stored = "";
        if (picture != null)
        {
            var id = Guid.NewGuid();
            var path = undo.PendingPicture(id);
            File.WriteAllBytes(path, picture.Data);
            File.WriteAllText(path + ".mime", picture.Mime);
            stored = id.ToString("N");
        }
        SetOverride(track, CoverKey, stored, pending: true, record);
    }

    private async Task<TagsSaveResultDto> CoverInFolder(Guid userId, IReadOnlyList<Guid> trackIds, NewPicture? picture, CancellationToken cancellationToken)
    {
        var folder = await AlbumFolder(trackIds, cancellationToken)
                     ?? throw new ArgumentException("The tracks are not one album alone in its folder.");
        var record = undo.Begin(userId, "cover");
        // Every image the save takes the place of (the folder's cover, and whatever has the new one's name) is moved
        // into the save's folder first, and written down; never overwritten
        var old = AlbumArtworkSource.FolderImage(folder);
        string? written = null;
        if (picture != null)
            written = Path.Combine(folder, "cover" + (picture.Mime == "image/png" ? ".png" : ".jpg"));
        foreach (var image in new[] { old, written }.OfType<string>().Distinct(RenamePlanner.PathComparer).Where(File.Exists))
        {
            var kept = $"image-{record.Images.Count}{Path.GetExtension(image)}";
            own.Add(image);
            File.Move(image, undo.FileIn(userId, record, kept));
            record.Images.Add(new UndoImage(image, kept, null, null));
            undo.Save(userId, record);
        }
        if (written != null)
        {
            var temp = written + TagWriter.TempSuffix;
            await File.WriteAllBytesAsync(temp, picture!.Data, cancellationToken);
            own.Add(written);
            File.Move(temp, written, overwrite: false);
            record.Images.Add(new UndoImage(written, null, written, Digest(picture.Data)));
            undo.Save(userId, record);
        }
        await ClearCoralCover(trackIds, record, cancellationToken);
        await context.SaveChangesAsync(cancellationToken);
        undo.Finish(userId, record);
        var results = trackIds.Select(id => new FileResultDto(id, "", FileOutcome.Saved, null, false)).ToList();
        return new TagsSaveResultDto(results, results.Count, true);
    }

    /// <summary>Only Coral: the album shows the picture, no file or folder gets it, and later scans keep it.</summary>
    private async Task<TagsSaveResultDto> CoverInCoral(Guid userId, IReadOnlyList<Guid> trackIds, NewPicture? picture, CancellationToken cancellationToken)
    {
        var albums = await context.Tracks.Where(t => trackIds.Contains(t.Id)).Select(t => t.AlbumId).Distinct().ToListAsync(cancellationToken);
        var record = undo.Begin(userId, "cover");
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
        undo.Finish(userId, record);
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

    private static string Digest(byte[] data) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data));

    /// <summary>
    /// Undo of a cover in Coral and of a folder image (the files' tags come back with the other files of the save): the
    /// image the save wrote goes only while it is what the save wrote, then the images it moved away come back.
    /// </summary>
    /// <summary>
    /// Folder images back: the image the save wrote goes only while its digest is the save's; the image that was there
    /// comes back only to a free name. One that can't come back stays kept, in <paramref name="left"/>.
    /// </summary>
    private async Task<List<FileResultDto>> UndoCover(Guid userId, UndoRecord record, UndoRecord left, CancellationToken cancellationToken)
    {
        await UndoArtworks(record, cancellationToken);
        var roots = await context.MusicLibraries.Select(l => l.LibraryPath).ToListAsync(cancellationToken);
        foreach (var image in Enumerable.Reverse(record.Images).Where(i => roots.Any(root => RenamePlanner.IsInside(i.Path, root))))
        {
            if (image.Written != null)
            {
                if (File.Exists(image.Written) && Digest(await File.ReadAllBytesAsync(image.Written, cancellationToken)) == image.WrittenDigest)
                {
                    own.Add(image.Written);
                    File.Delete(image.Written);
                }
                continue;
            }
            var kept = undo.FileIn(userId, record, image.Kept!);
            if (File.Exists(kept) && !File.Exists(image.Path) && Directory.Exists(Path.GetDirectoryName(image.Path)))
            {
                own.Add(image.Path);
                File.Move(kept, image.Path);
            }
            else if (File.Exists(kept))
                left.Images.Insert(0, image);
        }
        return [];
    }

    /// <summary>
    /// A waiting cover, written when the file is free. The row holds an id of Coral's own; anything else (or a picture
    /// that is gone) drops the row and writes nothing.
    /// </summary>
    private async Task<TagWriteResult?> WriteWaitingCover(EditedTrack track, TagOverride row, CancellationToken cancellationToken)
    {
        CoverChange cover;
        if (string.IsNullOrEmpty(row.Value))
            cover = CoverChange.Remove;
        else if (Guid.TryParseExact(row.Value, "N", out var id) && File.Exists(undo.PendingPicture(id)) && File.Exists(undo.PendingPicture(id) + ".mime"))
        {
            var path = undo.PendingPicture(id);
            var mime = (await File.ReadAllTextAsync(path + ".mime", cancellationToken)).Trim();
            cover = new CoverChange(new NewPicture(await File.ReadAllBytesAsync(path, cancellationToken), mime == "image/png" ? "image/png" : "image/jpeg", 0, 0));
        }
        else
        {
            logger.LogWarning("A waiting cover of {Path} has no picture; it is dropped", track.Path);
            return null;
        }
        return await WriteFile(track.Path, new TagChanges(new Dictionary<string, string?>(), cover), null, cancellationToken);
    }

    /// <summary>Removes a waiting cover's picture once it is written or dropped.</summary>
    private void DropPendingPicture(TagOverride row)
    {
        if (!string.IsNullOrEmpty(row.Value) && Guid.TryParseExact(row.Value, "N", out var id))
        {
            File.Delete(undo.PendingPicture(id));
            File.Delete(undo.PendingPicture(id) + ".mime");
        }
    }
}
