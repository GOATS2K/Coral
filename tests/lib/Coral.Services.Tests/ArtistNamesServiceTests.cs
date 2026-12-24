using Coral.Database.Models;
using Coral.Events;
using Coral.Services.ChannelWrappers;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>W19: merges and never-split names, on a small library of generated files.</summary>
public class ArtistNamesServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private record Library(MusicLibrary Entity, DirectoryInfo Folder);

    private IndexerService Indexer() => new(
        TestDatabase.Context,
        new SearchService(TestDatabase.Context, Substitute.For<IFavoritedMappingHelper>()),
        Substitute.For<ILogger<IndexerService>>(),
        new ArtworkService(TestDatabase.Context, Substitute.For<ILogger<ArtworkService>>()),
        Substitute.For<IEmbeddingService>());

    private IArtistNamesService Service() => new ArtistNamesService(
        TestDatabase.Context,
        new ArtistListService(TestDatabase.Context),
        new ChannelWrappers.ScanChannel(),
        Substitute.For<ILogger<ArtistNamesService>>());

    private async Task Scan(Library library)
    {
        var scanner = new DirectoryScanner(TestDatabase.Context, Substitute.For<ILogger<DirectoryScanner>>());
        var indexer = Indexer();
        await foreach (var _ in indexer.IndexDirectoryGroups(scanner.ScanLibrary(library.Entity, false), library.Entity, CancellationToken.None))
        {
        }

        await indexer.FinalizeIndexing(library.Entity, CancellationToken.None);
        TestDatabase.Context.ChangeTracker.Clear();
    }

    /// <summary>
    /// 6 tracks by "Pola &amp; Bryson", 1 by "Pola and Bryson", 1 solo by Pola; 2 by "DJ Marky", 1 by "Dj Marky".
    /// One album per artist tag.
    /// </summary>
    private async Task<Library> MakeLibrary()
    {
        var folder = Directory.CreateDirectory(TestDataRepository.GetTestFolder(Guid.NewGuid().ToString()));
        var source = Directory.GetFiles(TestDataRepository.MarsWhoDiscoveredMe.LibraryPath, "*.flac").Order().First();
        async Task Make(string artist, int count)
        {
            var album = Directory.CreateDirectory(Path.Combine(folder.FullName, $"{artist} ({Guid.NewGuid():N})"));
            for (var i = 1; i <= count; i++)
                await CliWrap.Cli.Wrap("ffmpeg")
                    .WithArguments(["-hide_banner", "-loglevel", "error", "-i", source, "-map", "0:a:0", "-map_metadata", "-1",
                        "-metadata", $"artist={artist}", "-metadata", $"album_artist={artist}", "-metadata", $"album={artist} LP",
                        "-metadata", $"title={artist} {i}", "-metadata", $"track={i}",
                        "-c:a", "flac", "-y", Path.Combine(album.FullName, $"{i:00}.flac")])
                    .ExecuteAsync();
        }

        await Make("Pola & Bryson", 6);
        await Make("Pola and Bryson", 1);
        await Make("Pola", 1);
        await Make("DJ Marky", 2);
        await Make("Dj Marky", 1);

        var entity = new MusicLibrary
        {
            Id = Guid.NewGuid(), LibraryPath = folder.FullName, LastScan = DateTime.MinValue, AudioFiles = [],
            CreatedAt = DateTime.UtcNow, UpdatedAt = DateTime.UtcNow,
        };
        TestDatabase.Context.MusicLibraries.Add(entity);
        await TestDatabase.Context.SaveChangesAsync();
        var library = new Library(entity, folder);
        await Scan(library);
        return library;
    }

    private Task<Guid> IdOf(string name) =>
        TestDatabase.Context.Artists.Where(a => a.Name == name).Select(a => a.Id).SingleAsync();

    private Task<bool> Exists(string name) => TestDatabase.Context.Artists.AnyAsync(a => a.Name == name);

    /// <summary>The main artists of each track, by title.</summary>
    private async Task<Dictionary<string, List<string>>> Credits() =>
        (await TestDatabase.Context.Tracks.AsNoTracking()
            .Select(t => new
            {
                t.Title,
                Artists = t.ArtistLinks.OrderBy(l => l.AppearanceOrder).Select(l => l.ArtistWithRole.Artist.Name).ToList(),
            })
            .ToListAsync())
        .ToDictionary(t => t.Title, t => t.Artists);

    private Task<int> TracksOf(string name) =>
        TestDatabase.Context.Tracks.CountAsync(t => t.ArtistLinks.Any(l => l.ArtistWithRole.Artist.Name == name));

    /// <summary>Changes every file's time, so the next scan reads them all again.</summary>
    private static void Touch(Library library)
    {
        foreach (var file in library.Folder.EnumerateFiles("*.flac", SearchOption.AllDirectories))
            file.LastWriteTimeUtc = DateTime.UtcNow.AddMinutes(5);
    }

    [Fact]
    public void Parse_NeverSplitName_StaysWhole_OnlyBetweenSeparators()
    {
        var rules = new ArtistNameRules(["Pola & Bryson"], new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Pola and Bryson"] = "Pola & Bryson",
        });
        Assert.Equal(["Pola & Bryson", "MC X"],
            ArtistCredits.Parse("pola & bryson, MC X", null, rules).Select(c => c.Name));
        Assert.Equal(["Pola & Bryson"], ArtistCredits.Parse("Pola and Bryson", null, rules).Select(c => c.Name));
        Assert.Equal(["Pola & Bryson", "Someone"],
            ArtistCredits.Parse("Pola & Bryson", "Track (Someone Remix)", rules).Select(c => c.Name));
        Assert.Equal(["Pola", "Brysonic"], ArtistCredits.Parse("Pola & Brysonic", null, rules).Select(c => c.Name));
        Assert.Equal(["XPola", "Bryson"], ArtistCredits.Parse("XPola & Bryson", null, rules).Select(c => c.Name));
        Assert.Equal(["Pola", "Bryson"], ArtistCredits.Parse("Pola & Bryson", null).Select(c => c.Name));
    }

    [Fact]
    public async Task Suggestions_FindSpellingsAndNamesCreditedTogether()
    {
        await MakeLibrary();
        var suggestions = await Service().GetSuggestions();

        var spelling = Assert.Single(suggestions.Spellings);
        Assert.Equal(["DJ Marky", "Dj Marky"], spelling.Artists.Select(a => a.Name));
        Assert.Equal(2, spelling.ReleaseCount);

        var together = Assert.Single(suggestions.CreditedTogether);
        Assert.Equal("Pola & Bryson", together.Name);
        Assert.Equal(6, together.SharedTrackCount);
        Assert.Equal([await IdOf("Pola"), await IdOf("Bryson")], together.ArtistIds);
        Assert.Equal(together.ArtistIds, together.Artists.Select(a => a.Id));
        Assert.Equal(["Pola", "Bryson"], together.Artists.Select(a => a.Name));
        Assert.Equal("Pola and Bryson", together.OtherSpelling?.Name);
        Assert.Equal(2, suggestions.Count);

        var spellingRule = await Service().KeepApart(spelling.Id);
        Assert.NotNull(spellingRule);
        Assert.Equal(spellingRule, await Service().KeepApart(spelling.Id));   // again: the same rule
        Assert.NotNull(await Service().KeepApart(together.Id));
        Assert.Null(await Service().KeepApart("nonsense"));
        Assert.Null(await Service().KeepApart("spelling:nosuchartist"));   // no two spellings to keep apart
        Assert.Equal(0, (await Service().GetSuggestions()).Count);

        // In the Done list, with their names
        var done = await Service().GetRules();
        var keptSpelling = Assert.Single(done, r => r.Id == spellingRule);
        Assert.Equal(ArtistNameRuleKind.KeptApart, keptSpelling.Kind);
        Assert.Null(keptSpelling.ArtistId);
        Assert.Equal(spelling.Artists.Select(a => a.Name), [keptSpelling.Name, .. keptSpelling.MergedNames]);
        var keptTogether = Assert.Single(done, r => r.Kind == ArtistNameRuleKind.KeptApart && r.Id != spellingRule);
        Assert.Equal("Pola & Bryson", keptTogether.Name);
        Assert.Equal(["Pola", "Bryson"], keptTogether.MergedNames);

        // A row without names (kept apart before names were stored) shows today's artists, not its key
        await TestDatabase.Context.ArtistSuggestionDismissals.Where(d => d.Id == spellingRule)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.Name, "djmarky").SetProperty(d => d.OtherNames, new List<string>()));
        TestDatabase.Context.ChangeTracker.Clear();
        var unnamed = Assert.Single(await Service().GetRules(), r => r.Id == spellingRule);
        Assert.Equal(["DJ Marky", "Dj Marky"], [unnamed.Name, .. unnamed.MergedNames]);

        // Undo: the suggestion comes back, once

        Assert.True(await Service().UndoKeepApart(spellingRule!.Value));
        Assert.False(await Service().UndoKeepApart(spellingRule.Value));
        Assert.False(await Service().UndoKeepApart(Guid.NewGuid()));
        var back = await Service().GetSuggestions();
        Assert.Equal(1, back.Count);
        Assert.Equal(spelling.Id, Assert.Single(back.Spellings).Id);
        Assert.DoesNotContain(await Service().GetRules(), r => r.Id == spellingRule);
    }

    [Fact]
    public async Task PreviewMerge_ListsEveryRelease_WithTheNameThatChanges_AndSavesNothing()
    {
        await MakeLibrary();
        var kept = await IdOf("DJ Marky");
        var merged = await IdOf("Dj Marky");
        var tracks = await TracksOf("Dj Marky");

        var result = await Service().PreviewMerge(kept, [merged]);

        Assert.Equal(ArtistNamesOutcome.Done, result.Outcome);
        var preview = result.Preview!;
        Assert.Equal("DJ Marky", preview.KeptName);
        Assert.Equal(preview.Releases.Count, preview.TotalCount);
        Assert.Equal(preview.Releases.Count(r => r.Changes), preview.ChangingCount);
        Assert.True(preview.ChangingCount >= 1);
        Assert.All(preview.Releases.Where(r => r.Changes), r => Assert.Equal("Dj Marky", r.CurrentArtistName));
        Assert.All(preview.Releases.Where(r => !r.Changes), r => Assert.Equal("DJ Marky", r.CurrentArtistName));
        Assert.All(preview.Releases, r => Assert.True(r.TrackCount > 0));
        Assert.Equal(preview.Releases.OrderByDescending(r => r.ReleaseYear ?? int.MinValue).Select(r => r.Id),
            preview.Releases.Select(r => r.Id));
        // Nothing saved
        Assert.True(await Exists("Dj Marky"));
        Assert.Equal(tracks, await TracksOf("Dj Marky"));
        Assert.Empty(await Service().GetRules());

        Assert.Equal(ArtistNamesOutcome.Invalid, (await Service().PreviewMerge(kept, [kept])).Outcome);
        Assert.Equal(ArtistNamesOutcome.NotFound, (await Service().PreviewMerge(kept, [Guid.NewGuid()])).Outcome);
    }

    [Fact]
    public async Task Merge_CreditsTheKeptArtist_SurvivesRescans_UndoRestoresExactly()
    {
        var library = await MakeLibrary();
        var kept = await IdOf("DJ Marky");
        var merged = await IdOf("Dj Marky");
        var me = TestDatabase.SignIn();
        TestDatabase.Context.FavoriteArtists.Add(new FavoriteArtist { Id = Guid.NewGuid(), ArtistId = merged, UserId = me });
        await TestDatabase.Context.SaveChangesAsync();
        TestDatabase.Context.ChangeTracker.Clear();

        var result = await Service().Merge(kept, [merged]);
        Assert.Equal(ArtistNamesOutcome.Done, result.Outcome);
        Assert.Equal(kept, result.Artist!.Id);
        Assert.Equal(2, result.Artist.ReleaseCount);
        Assert.True(result.Artist.Favorited);
        Assert.False(await Exists("Dj Marky"));
        Assert.Equal(3, await TracksOf("DJ Marky"));
        Assert.Equal(kept, await Service().ResolveArtistId(merged));
        var rule = Assert.Single(await Service().GetRules());
        Assert.Equal((ArtistNameRuleKind.Merge, "DJ Marky", kept), (rule.Kind, rule.Name, rule.ArtistId));
        Assert.Equal(["Dj Marky"], rule.MergedNames);
        // The merged-away spelling still finds the kept artist
        var found = await new ArtistListService(TestDatabase.Context)
            .GetArtists(0, 10, Dto.Models.ArtistSort.Default, "dj mark");
        Assert.Equal([kept], found.Data.Select(a => a.Id));

        Touch(library);
        await Scan(library);
        Assert.False(await Exists("Dj Marky"));
        Assert.Equal(3, await TracksOf("DJ Marky"));

        Assert.True(await Service().Undo(result.RuleId, ArtistNameRuleKind.Merge));
        Assert.Equal(merged, await IdOf("Dj Marky"));
        Assert.Equal(1, await TracksOf("Dj Marky"));
        Assert.Equal(2, await TracksOf("DJ Marky"));
        Assert.True(await TestDatabase.Context.FavoriteArtists.AnyAsync(f => f.ArtistId == merged));
        Assert.False(await TestDatabase.Context.FavoriteArtists.AnyAsync(f => f.ArtistId == kept));
        Assert.Empty(await Service().GetRules());
        Assert.False(await Service().Undo(result.RuleId, ArtistNameRuleKind.Merge));
    }

    [Fact]
    public async Task NeverSplit_MakesOneArtist_SurvivesRescans_SplitAgainRestores()
    {
        var library = await MakeLibrary();
        var pola = await IdOf("Pola");
        var bryson = await IdOf("Bryson");
        var otherSpelling = await IdOf("Pola and Bryson");

        var result = await Service().NeverSplit("Pola & Bryson", [otherSpelling]);
        Assert.Equal(ArtistNamesOutcome.Done, result.Outcome);
        Assert.Equal("Pola & Bryson", result.Artist!.Name);
        Assert.Equal(2, result.Artist.ReleaseCount);
        Assert.Equal(7, await TracksOf("Pola & Bryson"));
        Assert.Equal(["Pola"], (await Credits())["Pola 1"]);
        Assert.False(await Exists("Bryson"));
        Assert.False(await Exists("Pola and Bryson"));
        Assert.Empty((await Service().GetSuggestions()).CreditedTogether);
        var rule = Assert.Single(await Service().GetRules());
        Assert.Equal(ArtistNameRuleKind.NoSplit, rule.Kind);
        Assert.Equal(["Pola and Bryson"], rule.MergedNames);

        Touch(library);
        await Scan(library);
        Assert.Equal(7, await TracksOf("Pola & Bryson"));
        Assert.False(await Exists("Bryson"));

        Assert.False(await Service().Undo(result.RuleId, ArtistNameRuleKind.Merge));
        Assert.True(await Service().Undo(result.RuleId, ArtistNameRuleKind.NoSplit));
        Assert.Equal(["Pola", "Bryson"], (await Credits())["Pola & Bryson 1"]);
        Assert.Equal(pola, await IdOf("Pola"));
        Assert.Equal(bryson, await IdOf("Bryson"));
        Assert.Equal(otherSpelling, await IdOf("Pola and Bryson"));
        Assert.False(await Exists("Pola & Bryson"));
    }

    [Fact]
    public async Task NeverSplit_NoTagContainsTheName_SavesNothing()
    {
        await MakeLibrary();
        var result = await Service().NeverSplit("Nobody & Else", []);
        Assert.Equal(ArtistNamesOutcome.NoMatchingTags, result.Outcome);
        Assert.Equal("No tracks have an artist tag containing “Nobody & Else”.", result.Error);
        Assert.Empty(await Service().GetRules());
        Assert.Equal(ArtistNamesOutcome.NotFound, (await Service().NeverSplit("Pola & Bryson", [Guid.NewGuid()])).Outcome);
        Assert.Equal(ArtistNamesOutcome.Invalid, (await Service().Merge(Guid.NewGuid(), [])).Outcome);
    }
}
