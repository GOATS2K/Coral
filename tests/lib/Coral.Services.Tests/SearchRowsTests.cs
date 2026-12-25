using Coral.Database;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>
/// SearchRows: a changed track, album or artist finds its search row without reading the whole search table, and search
/// finds the same in the same order as with the triggers before it.
/// </summary>
public class SearchRowsTests : IDisposable
{
    private const int Tracks = 400, Albums = 40, Artists = 25;

    private static readonly string[] Words =
        ["moon", "moonlight", "saturn", "ring", "rings", "orbit", "titan", "dust", "comet", "nova", "red", "sea", "élan", "zenith", "io"];

    /// <summary>50 searches: words, starts of words, and two words.</summary>
    private static readonly string[] Queries =
    [
        .. Words, .. Words.Select(w => w[..2]), "track", "album", "artist", "nothing", "1",
        .. Words.Zip(Words.Skip(1), (a, b) => $"{a} {b}"), "track 12",
    ];

    private static readonly string[] Triggers =
        [.. new[] { "Tracks", "Albums", "Artists" }.SelectMany(t => new[] { $"{t}_fts_ai", $"{t}_fts_ad", $"{t}_fts_au" })];

    private readonly string _dir = Directory.CreateTempSubdirectory("coral-search-rows-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private async Task<CoralDbContext> Open(string name, bool before = false)
    {
        var db = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, name)}.db").Options);
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        await db.GetService<IMigrator>().MigrateAsync(before ? Before(db) : null);
        return db;
    }

    private static string Before(CoralDbContext db)
    {
        var migrations = db.Database.GetMigrations().ToList();
        return migrations[migrations.FindIndex(m => m.EndsWith("_SearchRows")) - 1];
    }

    private static Guid Id(int kind, int n) => new(kind, 0, 0, 0, 0, 0, 0, 0, 0, (byte)(n >> 8), (byte)n);

    private static string Text(Random random) => string.Join(' ', Enumerable.Range(0, 5).Select(_ => Words[random.Next(Words.Length)]));

    private static Task InsertTrack(CoralDbContext db, int n, string text) => TrackOwnReleaseMigrationTests.Insert(db, "Tracks", new()
    {
        ["Id"] = Id(1, n), ["AlbumId"] = Id(2, n % Albums), ["AudioFileId"] = Id(5, n), ["Title"] = $"Track {n}", ["SearchText"] = $"track {n} {text}",
    });

    private static async Task Fill(CoralDbContext db)
    {
        var random = new Random(1);
        await using var transaction = await db.Database.BeginTransactionAsync();
        await TrackOwnReleaseMigrationTests.Insert(db, "AudioMetadata", new() { ["Id"] = Id(6, 0) });
        await TrackOwnReleaseMigrationTests.Insert(db, "MusicLibraries", new() { ["Id"] = Id(7, 0) });
        for (var n = 0; n < Artists; n++)
        {
            await TrackOwnReleaseMigrationTests.Insert(db, "Artists", new() { ["Id"] = Id(3, n), ["Name"] = $"Artist {n}", ["SearchText"] = $"artist {n} {Text(random)}" });
            await TrackOwnReleaseMigrationTests.Insert(db, "ArtistsWithRoles", new() { ["Id"] = Id(4, n), ["ArtistId"] = Id(3, n) });
        }
        for (var n = 0; n < Albums; n++)
            await TrackOwnReleaseMigrationTests.Insert(db, "Albums", new() { ["Id"] = Id(2, n), ["Name"] = $"Album {n}", ["SearchText"] = $"album {n} {Text(random)}" });
        for (var n = 0; n < Tracks; n++)
        {
            await TrackOwnReleaseMigrationTests.Insert(db, "AudioFiles", new()
                { ["Id"] = Id(5, n), ["AudioMetadataId"] = Id(6, 0), ["LibraryId"] = Id(7, 0), ["FilePath"] = $"/{n}.flac" });
            await InsertTrack(db, n, Text(random));
            await TrackOwnReleaseMigrationTests.Insert(db, "ArtistWithRoleTrack", new() { ["ArtistsId"] = Id(4, n % Artists), ["TracksId"] = Id(1, n) });
        }
        await transaction.CommitAsync();
    }

    /// <summary>The same changes for the same seed: new texts, and tracks deleted and added again.</summary>
    private static async Task Change(CoralDbContext db, int seed)
    {
        var random = new Random(seed);
        await using var transaction = await db.Database.BeginTransactionAsync();
        for (var i = 0; i < 300; i++)
        {
            var track = Id(1, random.Next(Tracks));
            var album = Id(2, random.Next(Albums));
            var artist = Id(3, random.Next(Artists));
            var text = Text(random);
            switch (random.Next(5))
            {
                case 0:
                    var n = random.Next(Tracks);
                    await db.Tracks.Where(t => t.Id == Id(1, n)).ExecuteDeleteAsync();
                    await InsertTrack(db, n, text);
                    break;
                case 1:
                    await db.Albums.Where(a => a.Id == album).ExecuteUpdateAsync(set => set.SetProperty(a => a.SearchText, "album " + text));
                    break;
                case 2:
                    await db.Artists.Where(a => a.Id == artist).ExecuteUpdateAsync(set => set.SetProperty(a => a.SearchText, "artist " + text));
                    break;
                default:
                    await db.Tracks.Where(t => t.Id == track).ExecuteUpdateAsync(set => set.SetProperty(t => t.SearchText, "track " + text));
                    break;
            }
        }
        await transaction.CommitAsync();
    }

    /// <summary>What the 50 searches find, in their order.</summary>
    private static async Task<List<string>> Hits(CoralDbContext db)
    {
        var search = new SearchService(db, Substitute.For<IFavoritedMappingHelper>());
        var hits = new List<string>();
        foreach (var query in Queries)
        {
            var found = (await search.Search(query, limit: 1000)).Data;
            hits.Add($"{query}: tracks {string.Join(',', found.Tracks.Select(t => t.Id))} albums {string.Join(',', found.Albums.Select(a => a.Id))} "
                     + $"artists {string.Join(',', found.Artists.Select(a => a.Id))}");
        }
        return hits;
    }

    private static async Task<int> Count(CoralDbContext db, string sql) =>
        await db.Database.SqlQueryRaw<int>($"SELECT count(*) AS Value FROM {sql}").SingleAsync();

    /// <summary>Every search row has its row in the small table, and the other way round.</summary>
    private static async Task RowsMatch(CoralDbContext db)
    {
        foreach (var name in new[] { "Track", "Album", "Artist" })
        {
            Assert.Equal(0, await Count(db, $"(SELECT rowid, id FROM {name}Search EXCEPT SELECT SearchRow, Id FROM {name}SearchRows)"));
            Assert.Equal(0, await Count(db, $"(SELECT SearchRow, Id FROM {name}SearchRows EXCEPT SELECT rowid, id FROM {name}Search)"));
        }
    }

    [Fact]
    public async Task NoTriggerReadsAWholeTable()
    {
        await using var db = await Open("plans");
        var connection = (SqliteConnection)db.Database.GetDbConnection();
        foreach (var trigger in Triggers)
        {
            var whole = TriggerPlans.Of(connection, trigger).Where(TriggerPlans.ReadsAWholeTable).ToList();
            Assert.True(whole.Count == 0, $"{trigger} reads a whole table for each row: {string.Join(" | ", whole)}");
        }

        // The check sees the fault it is for: the update and delete triggers from before had it
        await db.GetService<IMigrator>().MigrateAsync(Before(db));
        foreach (var trigger in Triggers.Where(t => !t.EndsWith("_ai")))
            Assert.Contains(TriggerPlans.Of(connection, trigger), TriggerPlans.ReadsAWholeTable);
    }

    [Fact]
    public async Task SearchFindsTheSameInTheSameOrder_AsWithTheTriggersBefore()
    {
        Assert.Equal(50, Queries.Length);
        await using var old = await Open("old", before: true);
        await using var now = await Open("now", before: true);
        await Fill(old);
        await Fill(now);
        await Change(old, seed: 2);
        await Change(now, seed: 2);
        var before = await Hits(old);
        Assert.Equal(before, await Hits(now));

        await now.Database.MigrateAsync();
        Assert.Equal(before, await Hits(now));
        await RowsMatch(now);

        await Change(old, seed: 3);
        await Change(now, seed: 3);
        var changed = await Hits(old);
        Assert.NotEqual(before, changed);
        Assert.Equal(changed, await Hits(now));
        await RowsMatch(now);

        // Back to the triggers before
        await now.GetService<IMigrator>().MigrateAsync(Before(now));
        await Change(old, seed: 4);
        await Change(now, seed: 4);
        Assert.Equal(await Hits(old), await Hits(now));
    }

    [Fact]
    public async Task DoubleAndLeftoverSearchRowsOfAnOldDatabase()
    {
        await using var db = await Open("double", before: true);
        await Fill(db);
        var (twice, gone) = (Id(1, 5), Id(1, 999));
        await db.Database.ExecuteSqlRawAsync("INSERT INTO TrackSearch (id, search_text) VALUES ({0}, 'track double'), ({1}, 'track leftover')",
            twice.ToString().ToUpperInvariant(), gone.ToString().ToUpperInvariant());
        var before = await Hits(db);

        await db.Database.MigrateAsync();
        Assert.Equal(before, await Hits(db));
        await RowsMatch(db);

        // A change removes both rows, as before
        await db.Tracks.Where(t => t.Id == twice).ExecuteUpdateAsync(set => set.SetProperty(t => t.SearchText, "pluto"));
        Assert.Equal(1, await db.Database.SqlQueryRaw<int>("SELECT count(*) AS Value FROM TrackSearch WHERE id = {0}", twice.ToString().ToUpperInvariant()).SingleAsync());
        Assert.Equal(1, await Count(db, "TrackSearch WHERE TrackSearch MATCH 'pluto'"));
        Assert.Equal(0, await Count(db, "TrackSearch WHERE TrackSearch MATCH 'double'"));
    }

    [Fact]
    public async Task ACopyMadeWithVacuum_StillFindsItsRows()
    {
        await using (var db = await Open("library"))
        {
            await Fill(db);
            await Change(db, seed: 2);
            // Holes in the rowids: a VACUUM closes them in Tracks
            await db.Tracks.Where(t => t.SortIndex == 0 && t.SearchText.Contains("titan")).ExecuteDeleteAsync();
            await db.Database.ExecuteSqlRawAsync("VACUUM INTO {0}", Path.Combine(_dir, "copy.db"));
        }

        await using var copy = await Open("copy");
        await RowsMatch(copy);
        var track = await copy.Tracks.OrderByDescending(t => t.Id).Select(t => t.Id).FirstAsync();
        await copy.Tracks.Where(t => t.Id == track).ExecuteUpdateAsync(set => set.SetProperty(t => t.SearchText, "pluto"));
        var found = await copy.Database.SqlQueryRaw<string>("SELECT id AS Value FROM TrackSearch WHERE TrackSearch MATCH 'pluto'").ToListAsync();
        Assert.Equal([track.ToString().ToUpperInvariant()], found);
        Assert.Equal(await copy.Tracks.CountAsync(), await Count(copy, "TrackSearch"));
        await RowsMatch(copy);
    }

    [Fact]
    public async Task Refill_MakesTheSearchTablesAgain()
    {
        await using var db = await Open("refill");
        await Fill(db);
        var before = await Hits(db);
        await db.Database.ExecuteSqlRawAsync("DELETE FROM TrackSearch; DELETE FROM AlbumSearchRows;");

        await SearchIndex.Refill(db);

        Assert.Equal(before, await Hits(db));
        await RowsMatch(db);
        await Change(db, seed: 2);
        await RowsMatch(db);
    }
}
