using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Coral.Database;
using Coral.Services;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Coral.Cli.Commands;

/// <summary>
/// Measures playlist recommendations on a server's data folder, read-only: leave-one-out recall and distances per
/// playlist, and which playlist a track belongs to (nearest centre, on embeddings and on mood values).
/// </summary>
internal class MeasureRecommendationsCommand : AsyncCommand<MeasureRecommendationsCommand.Settings>
{
    /// <summary>A playlist needs this many tracks to be measured.</summary>
    private const int MinTracks = 5;

    public class Settings : CommandSettings
    {
        [CommandOption("--data <FOLDER>")]
        [Description("The server's data folder with coral.db and embeddings.db. Use a copy when the server runs.")]
        public string Data { get; set; } = "";

        [CommandOption("--playlist <ID>")]
        [Description("A playlist to measure. Repeat for more. Without it and --classify, every playlist with 5 or more tracks is measured.")]
        public string[] Playlists { get; set; } = [];

        [CommandOption("--classify <IDS>")]
        [Description("Playlist ids to compare, split by commas. Repeat for more groups.")]
        public string[] Classify { get; set; } = [];

        [CommandOption("--seed <SEED>")]
        [DefaultValue(1)]
        public int Seed { get; set; }

        [CommandOption("--max-held-out <COUNT>")]
        [Description("The most tracks to hide in one playlist.")]
        [DefaultValue(100)]
        public int MaxHeldOut { get; set; }

        public override ValidationResult Validate() =>
            string.IsNullOrWhiteSpace(Data) ? ValidationResult.Error("--data is required.") : ValidationResult.Success();
    }

    private sealed record PlaylistInfo(Guid Id, string Name, Guid? UserId, List<Guid> NewestFirst);

    private sealed record DistanceRow(string Label, IReadOnlyCollection<double> Values);

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        var data = Path.GetFullPath(settings.Data);
        var sqlite = Path.Combine(data, "coral.db");
        var duckdb = Path.Combine(data, "embeddings.db");
        if (!File.Exists(sqlite) || !File.Exists(duckdb))
            return CantOpen();

        await using var db = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite($"Data Source={sqlite};Mode=ReadOnly",
                o => o.UseQuerySplittingBehavior(QuerySplittingBehavior.SplitQuery))
            .Options);
        EmbeddingService embeddings;
        List<PlaylistInfo> all;
        try
        {
            embeddings = EmbeddingService.OpenReadOnly(NullLogger<EmbeddingService>.Instance, duckdb);
            all = await LoadPlaylists(db);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Console.Error.WriteLine(ex.Message);
            return CantOpen();
        }

        using var _ = embeddings;
        var library = new LibraryService(db, new ScanChannel(), NullLogger<LibraryService>.Instance, embeddings,
            new ArtworkMappingHelper(db), new FavoritedMappingHelper(db));
        var recommender = new PlaylistRecommender(library, embeddings);

        var byId = all.ToDictionary(p => p.Id);
        var chosen = new List<PlaylistInfo>();
        foreach (var id in settings.Playlists)
        {
            if (Guid.TryParse(id, out var guid) && byId.TryGetValue(guid, out var playlist)) chosen.Add(playlist);
            else Console.WriteLine($"Playlist {id} not found.");
        }

        if (settings.Playlists.Length == 0 && settings.Classify.Length == 0)
            chosen = all.Where(p => p.NewestFirst.Count >= MinTracks).ToList();

        foreach (var playlist in chosen)
            await MeasurePlaylist(playlist, db, embeddings, recommender, settings);

        foreach (var group in settings.Classify)
        {
            var playlists = new List<PlaylistInfo>();
            foreach (var id in group.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                if (Guid.TryParse(id, out var guid) && byId.TryGetValue(guid, out var playlist)) playlists.Add(playlist);
                else Console.WriteLine($"Playlist {id} not found.");
            }

            if (playlists.Count >= 2)
                await Classify(playlists, library, embeddings);
        }

        return 0;
    }

    private static int CantOpen()
    {
        Console.WriteLine("Can't open the data. Copy coral.db and embeddings.db to a new folder and use that folder.");
        return 1;
    }

    private static async Task<List<PlaylistInfo>> LoadPlaylists(CoralDbContext db)
    {
        var playlists = await db.Playlists
            .IgnoreQueryFilters()
            .Select(p => new
            {
                p.Id,
                p.Name,
                p.UserId,
                Tracks = p.Tracks.OrderBy(t => t.Position).Select(t => new { t.TrackId, t.CreatedAt }).ToList(),
            })
            .ToListAsync();
        return playlists
            .Select(p => new PlaylistInfo(p.Id, p.Name, p.UserId,
                p.Tracks.OrderByDescending(t => t.CreatedAt).Select(t => t.TrackId).Distinct().ToList()))
            .OrderBy(p => p.Name)
            .ToList();
    }

    /// <summary>Hides each track in turn and asks for recommendations of the rest, as the endpoint does.</summary>
    private static async Task MeasurePlaylist(PlaylistInfo playlist, CoralDbContext db, EmbeddingService embeddings,
        PlaylistRecommender recommender, Settings settings)
    {
        if (playlist.NewestFirst.Count < MinTracks)
        {
            Console.WriteLine($"{playlist.Name} has too few tracks.");
            Console.WriteLine();
            return;
        }

        // The owner's hidden tracks stay out of the list, as on the endpoint; they can't be found, so aren't measured
        db.CurrentUserId = playlist.UserId;
        var excluded = (await db.ExcludedTracks.Select(e => e.TrackId).ToListAsync()).ToHashSet();
        var vectors = await embeddings.GetEmbeddingsAsync(playlist.NewestFirst);
        // Empty (a "-" row) when fewer than 2 tracks have embeddings, as in a library not analysed yet
        var playlistDistances = PlaylistSpread.LeaveOneOutDistances(
            playlist.NewestFirst.Where(vectors.ContainsKey).Select(id => vectors[id]).ToList());

        var random = new Random(settings.Seed);
        var hidden = playlist.NewestFirst
            .Where(id => vectors.ContainsKey(id) && !excluded.Contains(id))
            .OrderBy(_ => random.Next())
            .Take(settings.MaxHeldOut)
            .ToList();

        var ranks = new List<int?>();
        var pickDistances = new List<double>();
        var past = 0;
        var times = new List<double>();
        foreach (var track in hidden)
        {
            var rest = playlist.NewestFirst.Where(id => id != track).ToList();
            var watch = Stopwatch.StartNew();
            var picks = await recommender.Recommend(rest, new Random(settings.Seed));
            times.Add(watch.Elapsed.TotalSeconds);
            var rank = picks.IndexOf(track);
            ranks.Add(rank >= 0 ? rank : null);

            var restVectors = rest.Where(vectors.ContainsKey).Select(id => vectors[id]).ToList();
            if (restVectors.Count < 2 || picks.Count == 0) continue;
            var limit = PlaylistSpread.LeaveOneOutDistances(restVectors).Max();
            var distances = await embeddings.GetDistancesAsync(PlaylistSpread.Centre(restVectors), picks);
            pickDistances.AddRange(distances.Values);
            past += distances.Values.Count(d => d > limit);
        }

        Console.WriteLine($"Playlist {playlist.Name} ({playlist.NewestFirst.Count} tracks, {hidden.Count} measured)");
        Console.WriteLine($"  Recall@10: {Percent(RecommendationMetrics.Recall(ranks, 10))}  " +
                          $"Recall@50: {Percent(RecommendationMetrics.Recall(ranks, 50))}");
        WriteDistances([new DistanceRow("Playlist", playlistDistances), new DistanceRow("Picks", pickDistances)]);
        Console.WriteLine($"  Picks past the playlist's farthest track: " +
                          $"{Percent(pickDistances.Count == 0 ? 0 : (double)past / pickDistances.Count)}");
        if (times.Count > 0)
            Console.WriteLine($"  Time per call: {Seconds(times.Average())} s (slowest {Seconds(times.Max())} s)");
        Console.WriteLine();
    }

    private static void WriteDistances(IReadOnlyList<DistanceRow> rows)
    {
        double[] quantiles = [0.25, 0.5, 0.75, 0.9, 1];
        Console.WriteLine("  Distance to centre    p25   p50   p75   p90   max");
        foreach (var row in rows)
        {
            var values = quantiles.Select(q => (row.Values.Count == 0
                ? "-"
                : RecommendationMetrics.Percentile(row.Values, q).ToString("0.00", CultureInfo.InvariantCulture)).PadLeft(6));
            Console.WriteLine($"    {row.Label,-16}{string.Concat(values)}");
        }
    }

    /// <summary>Leave-one-out nearest centre on embeddings and on mood values, over tracks in exactly one playlist.</summary>
    private static async Task Classify(List<PlaylistInfo> playlists, ILibraryService library,
        EmbeddingService embeddings)
    {
        var labels = new Dictionary<Guid, List<int>>();
        for (var i = 0; i < playlists.Count; i++)
        {
            foreach (var track in playlists[i].NewestFirst)
            {
                if (!labels.TryGetValue(track, out var list)) labels[track] = list = [];
                list.Add(i);
            }
        }

        var single = labels.Where(l => l.Value.Count == 1).Select(l => l.Key).ToList();
        var vectors = await embeddings.GetEmbeddingsAsync(single);
        var features = await library.GetMoodFeatures(single);
        var spread = await library.GetFeatureSpread();
        var used = single
            .Where(id => vectors.ContainsKey(id) && features.TryGetValue(id, out var f) && f.Features.IsRated)
            .ToList();

        var onEmbeddings = RecommendationMetrics.NearestCentreAccuracy(
            used.Select(id => new LabelledPoint(id, labels[id][0], RecommendationMetrics.Unit(vectors[id]))).ToList(),
            RecommendationMetrics.Cosine);
        var onMood = RecommendationMetrics.NearestCentreAccuracy(
            used.Select(id => new LabelledPoint(id, labels[id][0],
                PlaylistRecommendationScorer.Scale(features[id].Features, spread))).ToList(),
            RecommendationMetrics.Euclidean);

        Console.WriteLine($"Playlist group {string.Join(" / ", playlists.Select(p => p.Name))} " +
                          $"({labels.Count} tracks, {labels.Count - used.Count} skipped)");
        Console.WriteLine($"  Embeddings: {Percent(onEmbeddings.Accuracy)}  Mood: {Percent(onMood.Accuracy)}");
        Console.WriteLine();
    }

    private static string Percent(double share) => $"{Math.Round(share * 100):0}%";

    private static string Seconds(double seconds) => seconds.ToString("0.00", CultureInfo.InvariantCulture);
}
