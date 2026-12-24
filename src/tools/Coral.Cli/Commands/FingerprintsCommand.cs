using System.Diagnostics;
using Coral.Database;
using Coral.Inference;
using Coral.Services;
using Microsoft.EntityFrameworkCore;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Coral.Cli.Commands;

/// <summary>Makes the chroma fingerprints of analysed tracks that have none, as the server's FingerprintWorker does.</summary>
internal class FingerprintsCommand(IEmbeddingService store, IChromaReader reader, CoralDbContext dbContext, IAnsiConsole console)
    : AsyncCommand<FingerprintsCommand.Settings>
{
    public class Settings : CommandSettings
    {
        [CommandOption("-c|--concurrency")]
        public int Concurrency { get; set; } = 4;
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        await store.InitializeAsync();
        var ids = (await store.GetTrackIdsWithoutFingerprintAsync(Chroma.Version)).ToHashSet();
        var tracks = await dbContext.Tracks.Where(t => ids.Contains(t.Id))
            .Select(t => new { t.Id, t.AudioFile.FilePath }).ToListAsync();
        console.MarkupLine($"{tracks.Count} tracks have no fingerprint.");

        var clock = Stopwatch.StartNew();
        var made = 0;
        await Parallel.ForEachAsync(tracks, new ParallelOptions { MaxDegreeOfParallelism = settings.Concurrency },
            async (track, ct) =>
            {
                try
                {
                    await store.InsertFingerprintAsync(track.Id, await reader.FingerprintAsync(track.FilePath, ct));
                    Interlocked.Increment(ref made);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    console.MarkupLineInterpolated($"[red]{track.FilePath}: {ex.Message}[/]");
                }
            });
        console.MarkupLine($"Made {made} fingerprints in {clock.Elapsed.TotalSeconds:F1} s.");
        return made == tracks.Count ? 0 : 1;
    }
}
