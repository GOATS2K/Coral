using System.Diagnostics;
using Coral.Database;
using Coral.Database.Models;
using Coral.Services.Indexer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Reads the label, catalog number, UPC and date tags of tracks indexed before Coral read them by every name
/// (<see cref="ReleaseTags"/>), and drops track numbers above 9999. A scan skips files that haven't changed, so it
/// never reads them again. Reads tags only, no audio, and writes no file. No track changes album: the year albums
/// are grouped by stays. A file that is missing keeps its album's values (the schema migration copied them).
/// Stopped half way, it runs again from the start: each batch is saved whole, the search text is written in one
/// transaction, and reading a file twice gives the same.
/// </summary>
public class ReadReleaseTags : IDataMigration
{
    private const int BatchSize = 500;

    private const int ParallelReads = 4;

    private static readonly TimeSpan ProgressEvery = TimeSpan.FromSeconds(30);

    /// <summary>A file's tags; null when the file is missing. Error: why it couldn't be read.</summary>
    private record FileTags(ReleaseTags? Tags, int? Number, bool AlbumTagged, string? Error);

    private static FileTags? ReadFile(string path, int? groupYear)
    {
        if (!File.Exists(path))
            return null;
        try
        {
            var atl = AtlFile.Read(path);
            // The year a scan grouped its album by, which can come from the folder's other files
            return new FileTags(ReleaseTags.Read(atl, groupYear ?? atl.Year), ReleaseTags.TrackNumber(atl.TrackNumber),
                !string.IsNullOrWhiteSpace(atl.Album), null);
        }
        catch (Exception ex)
        {
            return new FileTags(null, null, false, ex.Message);
        }
    }

    public string Id => "2026_12_24_01_ReadReleaseTags";

    public string Description => "Read labels, catalogue numbers, UPCs and dates";

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var logger = services.GetRequiredService<ILogger<ReadReleaseTags>>();
        var started = Stopwatch.StartNew();

        // In the order of their paths: a folder's files are read one after the other, as they often lie on the disk
        var ids = await context.Tracks.OrderBy(t => t.AudioFile.FilePath).Select(t => t.Id).ToListAsync(cancellationToken);
        logger.LogInformation("Reading labels, catalogue numbers, UPCs and dates of {Count} tracks", ids.Count);
        if (!AtlFile.DateTextReadable)
            logger.LogWarning("Couldn't read dates as written. Albums keep their year only.");

        var labels = await context.RecordLabels.ToDictionaryAsync(l => l.Name, l => l.Id, StringComparer.Ordinal, cancellationToken);
        var read = new List<Guid>();
        int withLabel = 0, withCatalog = 0, withUpc = 0, withDate = 0, skipped = 0;
        var numbersDropped = false;
        var done = 0;
        var lastProgress = started.Elapsed;
        foreach (var batch in ids.Chunk(BatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (started.Elapsed - lastProgress >= ProgressEvery)
            {
                logger.LogInformation("Read the tags of {Done} of {Count} tracks", done, ids.Count);
                lastProgress = started.Elapsed;
            }
            done += batch.Length;
            var tracks = await context.Tracks
                .Include(t => t.AudioFile)
                .Where(t => batch.Contains(t.Id))
                .OrderBy(t => t.AudioFile.FilePath)
                .ToListAsync(cancellationToken);

            // Reads only, a few files at a time: a disk or a network drive answers several reads faster than one
            // after the other. The database waits until the batch is read.
            var files = new FileTags?[tracks.Count];
            await Parallel.ForEachAsync(Enumerable.Range(0, tracks.Count),
                new ParallelOptions { MaxDegreeOfParallelism = ParallelReads, CancellationToken = cancellationToken },
                (i, _) =>
                {
                    files[i] = ReadFile(tracks[i].AudioFile.FilePath, tracks[i].OwnReleaseYear);
                    return ValueTask.CompletedTask;
                });

            for (var i = 0; i < tracks.Count; i++)
            {
                var track = tracks[i];
                if (files[i] is not { Error: null } file)
                {
                    skipped++;
                    if (files[i]?.Error is { } error)
                        logger.LogWarning("Couldn't read the tags of {File}: {Error}", track.AudioFile.FilePath, error);
                    continue;
                }
                var tags = file.Tags!;

                if (tags.Label != null && !labels.ContainsKey(tags.Label))
                {
                    var label = new RecordLabel { Id = Guid.NewGuid(), Name = tags.Label, CreatedAt = DateTime.UtcNow };
                    context.RecordLabels.Add(label);
                    labels[label.Name] = label.Id;
                }
                track.OwnLabelId = tags.Label == null ? null : labels[tags.Label];
                track.OwnCatalogNumber = tags.CatalogNumber;
                track.OwnUpc = tags.Upc;
                track.OwnReleaseDate = tags.Date;
                // Whether the file has an album tag, as a scan keeps it, for a track an older scan stored without it:
                // only albums with a tag get these values (AlbumReleaseInfo)
                track.OwnAlbumTagged ??= file.AlbumTagged;
                // Only a number that is too big changes: one a scan took from the file name stays
                if (track.TrackNumber > ReleaseTags.MaxTrackNumber && file.Number == null)
                {
                    track.TrackNumber = null;
                    numbersDropped = true;
                }
                read.Add(track.Id);

                if (tags.Label != null) withLabel++;
                if (tags.CatalogNumber != null) withCatalog++;
                if (tags.Upc != null) withUpc++;
                if (tags.Date is { Length: 10 }) withDate++;
            }

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
        }

        if (numbersDropped)
            await AlbumTrackOrder.Refresh(context, cancellationToken);
        var changed = await AlbumReleaseInfo.Refresh(context, cancellationToken);
        if (changed.Count > 0)
            logger.LogInformation("Updated the label, catalogue number, UPC or date of {Count} albums", changed.Count);
        await AlbumSearchText.Refresh(context, null, cancellationToken);
        await TrackSearchText.Refresh(context, read, cancellationToken);
        // The files are read by their paths. Tracks with the same score stay in the order they were added
        await SearchIndex.Refill(context, cancellationToken);
        await UnusedLabels.Delete(context, cancellationToken);

        logger.LogInformation(
            "Read the tags of {Count} tracks in {Seconds:F1} s. {Labels} have a label, {Catalogs} a catalogue number, " +
            "{Upcs} a UPC and {Dates} a full date. Skipped {Skipped} missing or unreadable files.",
            ids.Count, started.Elapsed.TotalSeconds, withLabel, withCatalog, withUpc, withDate, skipped);
    }
}
