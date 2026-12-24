using System.ComponentModel;
using System.Text.Json;
using Coral.Database;
using Coral.Services;
using Coral.Services.Mixes;
using Microsoft.EntityFrameworkCore;
using Spectre.Console;
using Spectre.Console.Cli;

namespace Coral.Cli.Commands;

/// <summary>Names the library's tunes in a mix, with their times; the rest is unknown.</summary>
internal class IdentifyMixCommand(IEmbeddingService store, IMixIdentifier identifier, CoralDbContext dbContext, IAnsiConsole console)
    : AsyncCommand<IdentifyMixCommand.Settings>
{
    public class Settings : CommandSettings
    {
        [CommandArgument(0, "<mix>")]
        [Description("The mix's audio file")]
        public string Mix { get; set; } = "";

        [CommandOption("--live")]
        [Description("Tempos up to ±10 % (else ±6 %)")]
        public bool Live { get; set; }

        [CommandOption("--threads")]
        public int? Threads { get; set; }

        [CommandOption("--json")]
        [Description("Also write the segments (and every step's best scores) to this file")]
        public string? Json { get; set; }
    }

    public override async Task<int> ExecuteAsync(CommandContext context, Settings settings)
    {
        await store.InitializeAsync();
        var result = await identifier.IdentifyAsync(settings.Mix, new MixSearchOptions(settings.Live, Threads: settings.Threads));
        var titles = await MixReport.TitlesAsync(dbContext, result);
        MixReport.Print(console, result, titles);
        if (settings.Json != null)
            await File.WriteAllTextAsync(settings.Json, JsonSerializer.Serialize(MixReport.ToJson(result, titles),
                new JsonSerializerOptions { WriteIndented = true }));
        return 0;
    }
}

internal static class MixReport
{
    public static async Task<Dictionary<Guid, string>> TitlesAsync(CoralDbContext dbContext, MixResult result)
    {
        var ids = result.Segments.SelectMany(s => s.Candidates).Select(c => c.TrackId)
            .Concat(result.Steps.SelectMany(s => s.Ranked.Take(3)).Select(s => result.TrackIds[s.Track]))
            .Distinct().ToList();
        return await dbContext.Tracks.Where(t => ids.Contains(t.Id))
            .Select(t => new { t.Id, t.Title, Artist = t.Artists.Select(a => a.Artist.Name).FirstOrDefault() })
            .ToDictionaryAsync(t => t.Id, t => $"{t.Artist} - {t.Title}");
    }

    public static string Time(double seconds) => TimeSpan.FromSeconds(seconds).ToString(@"h\:mm\:ss");

    public static void Print(IAnsiConsole console, MixResult result, IReadOnlyDictionary<Guid, string> titles)
    {
        var table = new Table().AddColumns("Start", "End", "Tune", "Score", "Tempo", "At");
        foreach (var segment in result.Segments)
        {
            if (!segment.Known)
            {
                table.AddRow(Time(segment.Start), Time(segment.End), "[grey]unknown[/]", "", "", "");
                continue;
            }
            var names = string.Join(" | ", segment.Candidates.Select(c => titles.GetValueOrDefault(c.TrackId, c.TrackId.ToString())));
            var first = segment.Candidates[0];
            table.AddRow(Time(segment.Start), Time(segment.End), Markup.Escape(names), $"{first.Score:F3}",
                $"{(first.Tempo - 1) * 100:+0;-0;0} %{(first.Pitch ? " pitch" : "")}", Time(first.Position));
        }
        console.Write(table);
        var t = result.Times;
        console.MarkupLine($"{Time(result.DurationSeconds)} of mix, {result.Steps.Count} steps. Read {t.Read.TotalSeconds:F1} s, " +
                           $"load {t.Load.TotalSeconds:F1} s, rough {t.Rough.TotalSeconds:F1} s, exact {t.Exact.TotalSeconds:F1} s, " +
                           $"total {t.Total.TotalSeconds:F1} s.");
    }

    public static object ToJson(MixResult result, IReadOnlyDictionary<Guid, string> titles) => new
    {
        duration = result.DurationSeconds,
        times = new
        {
            read = result.Times.Read.TotalSeconds, load = result.Times.Load.TotalSeconds,
            rough = result.Times.Rough.TotalSeconds, exact = result.Times.Exact.TotalSeconds,
        },
        segments = result.Segments.Select(s => new
        {
            start = s.Start, end = s.End,
            candidates = s.Candidates.Select(c => new
            {
                track = c.TrackId, title = titles.GetValueOrDefault(c.TrackId), score = c.Score, tempo = c.Tempo,
                pitch = c.Pitch, position = c.Position,
            }),
        }),
        steps = result.Steps.Select(s => new
        {
            start = s.Start,
            best = s.Ranked.Take(3).Select(r => new
            {
                title = titles.GetValueOrDefault(result.TrackIds[r.Track]), score = r.Score, tempo = r.Tempo,
                pitch = r.Pitch, position = r.Position,
            }),
        }),
    };
}
