using Coral.Database;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>
/// Reads the key and BPM tags of tracks indexed before Coral read them. A scan skips files that haven't changed,
/// so it never reads these tags again. Reads tags only, no audio.
/// </summary>
public class ReadKeyAndBpmTags : IDataMigration
{
    private const int BatchSize = 500;

    public string Id => "2026_12_16_01_ReadKeyAndBpmTags";

    public string Description => "Read key and BPM tags of indexed tracks";

    public async Task Run(IServiceProvider services, CancellationToken cancellationToken)
    {
        var context = services.GetRequiredService<CoralDbContext>();
        var logger = services.GetRequiredService<ILogger<ReadKeyAndBpmTags>>();

        // Tracks with a key or BPM already have their tags read; the rest are read in id order, a batch at a time.
        var ids = await context.Tracks
            .Where(t => t.MusicalKey == null && t.Bpm == null)
            .OrderBy(t => t.Id)
            .Select(t => t.Id)
            .ToListAsync(cancellationToken);

        int keys = 0, bpms = 0, skipped = 0;
        foreach (var batch in ids.Chunk(BatchSize))
        {
            var tracks = await context.Tracks
                .Include(t => t.AudioFile)
                .Where(t => batch.Contains(t.Id))
                .ToListAsync(cancellationToken);

            foreach (var track in tracks)
            {
                // A missing file (a library folder that is offline) keeps no values. Its tags are read when the file changes.
                if (!File.Exists(track.AudioFile.FilePath))
                {
                    skipped++;
                    continue;
                }

                KeyAndBpmTags tags;
                try
                {
                    tags = MusicalKeys.ReadTags(Indexer.AtlFile.Read(track.AudioFile.FilePath));
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    skipped++;
                    logger.LogWarning("Couldn't read the tags of {File}: {Error}", track.AudioFile.FilePath, ex.Message);
                    continue;
                }

                if (tags.MusicalKey != null) keys++;
                if (tags.Bpm != null) bpms++;
                MusicalKeys.Apply(track, tags);
            }

            await context.SaveChangesAsync(cancellationToken);
            context.ChangeTracker.Clear();
        }

        logger.LogInformation("Read tags of {Count} tracks: {Keys} keys, {Bpms} BPMs, {Skipped} missing or unreadable",
            ids.Count, keys, bpms, skipped);
    }
}
