using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;
using Coral.Database;
using Coral.Inference;
using Coral.Services;
using Coral.Services.Mixes;
using Microsoft.EntityFrameworkCore;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Coral.Cli.Commands;

/// <summary>
/// Runs the mix search on test mixes made by src/tools/mix-test/make-mixes.py and compares the result with each mix's
/// truth file: wrong names (there must be none), tunes named, and how far the times are off. Tunes the truth file
/// marks as not owned are left out of the search. With --tracks, the search also holds made-up tracks (real
/// fingerprints played backwards or in another key) up to that many, to time it on a large library.
/// </summary>
internal class MixTestCommand(IEmbeddingService store, IMixIdentifier identifier, CoralDbContext dbContext, IAnsiConsole console)
    : AsyncCommand<MixTestCommand.Settings>
{
    /// <summary>A tune counts as playing in a named segment when they share this much time.</summary>
    private const double MinOverlap = 10;

    /// <summary>Owned tunes heard this long are counted as ones to name.</summary>
    private const double MinHeard = 45;

    public class Settings : CommandSettings
    {
        [CommandArgument(0, "<truth>")]
        [Description("Truth files (JSON) written by make-mixes.py")]
        public string[] Truth { get; set; } = [];

        [CommandOption("--tracks")]
        [Description("Fill the search with made-up tracks up to this many")]
        public int Tracks { get; set; }

        [CommandOption("--threads")]
        public int? Threads { get; set; }

        [CommandOption("--json")]
        [Description("Write each mix's result next to its truth file (<mix>.result.json)")]
        public bool Json { get; set; }
    }

    private sealed record Tune(string Path, bool Owned, double Start, double End, double Offset, double Tempo, bool Keylock);

    /// <summary>How a made-up track is made from a real one: played backwards, and moved this many semitones.</summary>
    private sealed record DecoyVariant(bool Backwards, int Semitones);

    private sealed record Truth(string Mix, double Duration, bool Live, List<Tune> Tunes);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        NumberHandling = JsonNumberHandling.AllowReadingFromString,
    };

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        await store.InitializeAsync();
        var paths = await dbContext.AudioFiles.Join(dbContext.Tracks, a => a.Id, t => t.AudioFileId, (a, t) => new { a.FilePath, t.Id })
            .ToDictionaryAsync(x => x.FilePath, x => x.Id);
        var all = await store.GetFingerprintsAsync(Chroma.Version);
        console.MarkupLine($"{all.Count} fingerprints in the library.");

        var wrongTotal = 0;
        int namedTotal = 0, toNameTotal = 0;
        var startErrors = new List<double>();
        var endErrors = new List<double>();
        var times = new List<double>();
        foreach (var file in settings.Truth)
        {
            var truth = JsonSerializer.Deserialize<Truth>(await File.ReadAllTextAsync(file), JsonOptions)!;
            var mixPath = Path.IsPathRooted(truth.Mix) ? truth.Mix : Path.Combine(Path.GetDirectoryName(Path.GetFullPath(file))!, truth.Mix);
            var notOwned = truth.Tunes.Where(t => !t.Owned && paths.ContainsKey(t.Path)).Select(t => paths[t.Path]).ToHashSet();
            var library = all.Where(f => !notOwned.Contains(f.TrackId)).ToList();
            if (settings.Tracks > library.Count) library.AddRange(Decoys(library, settings.Tracks - library.Count).ToList());
            var index = FingerprintIndex.Build(library);

            var result = await identifier.IdentifyAsync(mixPath, new MixSearchOptions(truth.Live, Threads: settings.Threads),
                index: index);
            var titles = await MixReport.TitlesAsync(dbContext, result);
            console.MarkupLineInterpolated($"[bold]{Path.GetFileName(mixPath)}[/] ({index.Count} tracks{(truth.Live ? ", live" : "")})");
            MixReport.Print(console, result, titles);
            times.Add(result.Times.Rough.TotalSeconds + result.Times.Exact.TotalSeconds);
            if (settings.Json)
                await File.WriteAllTextAsync(Path.ChangeExtension(file, ".result.json"),
                    JsonSerializer.Serialize(MixReport.ToJson(result, titles), new JsonSerializerOptions { WriteIndented = true }));

            // Score the named segments
            var owned = truth.Tunes.Where(t => t.Owned && paths.ContainsKey(t.Path)).ToList();
            var named = new HashSet<Tune>();
            var wrong = 0;
            foreach (var segment in result.Segments.Where(s => s.Known))
            {
                var playing = owned.Where(t => Overlap(t, segment) >= Math.Min(MinOverlap, (segment.End - segment.Start) / 2)
                                               && segment.Candidates.Any(c => c.TrackId == paths[t.Path])).ToList();
                if (playing.Count == 0)
                {
                    wrong++;
                    var name = titles.GetValueOrDefault(segment.Candidates[0].TrackId, "a made-up track");
                    console.MarkupLineInterpolated($"[red]Wrong: {MixReport.Time(segment.Start)}–{MixReport.Time(segment.End)} {name}[/]");
                    continue;
                }
                var tune = playing.MaxBy(t => Overlap(t, segment))!;
                if (named.Add(tune))
                {
                    startErrors.Add(Math.Abs(segment.Start - tune.Start));
                    endErrors.Add(Math.Abs(segment.End - tune.End));
                }
            }
            var toName = owned.Where(t => t.End - t.Start >= MinHeard).ToList();
            var missed = toName.Where(t => !named.Contains(t)).ToList();
            foreach (var tune in missed)
            {
                var tempo = $"{(tune.Tempo - 1) * 100:+0.0;-0.0} %{(tune.Keylock ? "" : " pitch")}";
                console.MarkupLineInterpolated(
                    $"[yellow]Not named: {MixReport.Time(tune.Start)}–{MixReport.Time(tune.End)} {Path.GetFileNameWithoutExtension(tune.Path)} ({tempo})[/]");
            }
            console.MarkupLine($"Named {toName.Count - missed.Count} of {toName.Count} owned tunes, {wrong} wrong.");
            console.WriteLine();
            wrongTotal += wrong;
            namedTotal += toName.Count - missed.Count;
            toNameTotal += toName.Count;
        }

        console.MarkupLine($"[bold]{settings.Truth.Length} mixes: named {namedTotal} of {toNameTotal} owned tunes, {wrongTotal} wrong.[/]");
        if (startErrors.Count > 0)
            console.MarkupLine($"Start off by {Median(startErrors):F0} s (median), end by {Median(endErrors):F0} s. " +
                               $"Search {times.Average():F1} s a mix on average, {times.Max():F1} s at most.");
        return wrongTotal == 0 ? 0 : 1;
    }

    private static double Overlap(Tune tune, MixSegment segment) =>
        Math.Min(tune.End, segment.End) - Math.Max(tune.Start, segment.Start);

    private static double Median(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted[sorted.Count / 2];
    }

    /// <summary>
    /// Made-up tracks with real statistics: a real fingerprint played backwards in any key, or forwards 3 to 9
    /// semitones away (a tempo of ±10 % moves the pitch less than 2 semitones, so these never sound like the real one).
    /// </summary>
    private static IEnumerable<StoredFingerprint> Decoys(List<StoredFingerprint> real, int count)
    {
        var variants = new List<DecoyVariant>();
        for (var s = 0; s < Chroma.Bins; s++) variants.Add(new DecoyVariant(true, s));
        for (var s = 3; s <= 9; s++) variants.Add(new DecoyVariant(false, s));
        var made = 0;
        for (var round = 0; made < count; round++)
        {
            var variant = variants[round % variants.Count];
            var backwards = variant.Backwards;
            var semitones = variant.Semitones;
            // After every variant was used once, start later in the track, so each copy is new.
            var skip = round / variants.Count * 37;
            foreach (var source in real)
            {
                if (made == count) yield break;
                var frames = source.Frames.Length / Chroma.Bins;
                if (frames - skip < MixMatcher.WindowFrames * 2) continue;
                var bytes = new byte[(frames - skip) * Chroma.Bins];
                for (var j = 0; j < frames - skip; j++)
                {
                    var from = backwards ? frames - 1 - skip - j : j + skip;
                    for (var c = 0; c < Chroma.Bins; c++)
                        bytes[j * Chroma.Bins + c] = source.Frames[from * Chroma.Bins + (c + semitones) % Chroma.Bins];
                }
                made++;
                yield return new StoredFingerprint(Guid.NewGuid(), bytes);
            }
            if (round > 100 * variants.Count) yield break;
        }
    }
}
