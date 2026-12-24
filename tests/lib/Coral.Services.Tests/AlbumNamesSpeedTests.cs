using System.Collections.Concurrent;
using System.Data.Common;
using System.Diagnostics;
using Coral.Database.Models;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Coral.TestProviders;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;
using Xunit.Abstractions;

namespace Coral.Services.Tests;

/// <summary>
/// A change of the choice for albums without a name on a library as large as a real one: 28,752 tracks, 5,052 albums,
/// 1,948 loose files in 180 folders, 40,000 labels and genres. A query that reads a whole table once per folder made it
/// take 26 minutes.
/// </summary>
public class AlbumNamesSpeedTests(ITestOutputHelper output)
{
    private const int Tracks = 28_752, Albums = 5_052, LooseFiles = 1_948, LooseFolders = 180, Labels = 40_000, Artists = 900, LooseArtists = 344;

    /// <summary>More runs of one statement than this: it runs per folder, per album or per track.</summary>
    private const int Often = 20;

    private sealed class Statement
    {
        public int Runs;
        public TimeSpan Time;
        public string Plan = "";
    }

    /// <summary>Every statement by its text without the values, with its query plan as SQLite gives it.</summary>
    private sealed class Statements : DbCommandInterceptor
    {
        public readonly ConcurrentDictionary<string, Statement> All = new();
        public bool Listening;

        public override ValueTask<DbDataReader> ReaderExecutedAsync(DbCommand command, CommandExecutedEventData data,
            DbDataReader result, CancellationToken cancellationToken = default)
        {
            Add(command, data.Duration);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<int> NonQueryExecutedAsync(DbCommand command, CommandExecutedEventData data, int result,
            CancellationToken cancellationToken = default)
        {
            Add(command, data.Duration);
            return ValueTask.FromResult(result);
        }

        private void Add(DbCommand command, TimeSpan duration)
        {
            if (!Listening) return;
            // The bulk insert's lookups have their values in the text
            var text = System.Text.RegularExpressions.Regex.Replace(command.CommandText, "'(?:[^']|'')*'", "?");
            var statement = All.GetOrAdd(text, _ => new Statement { Plan = PlanOf(command) });
            statement.Runs++;
            statement.Time += duration;
        }

        private static string PlanOf(DbCommand command)
        {
            using var explain = ((SqliteConnection)command.Connection!).CreateCommand();
            explain.Transaction = (SqliteTransaction?)command.Transaction;
            // SQLite's plan leaves out triggers. The one for search reads the whole search table
            explain.CommandText = "SELECT count(*) FROM sqlite_master WHERE type = 'trigger' AND name = $name";
            var updated = System.Text.RegularExpressions.Regex.Match(command.CommandText, """^\s*UPDATE "(\w+)".*?"SearchText" =""", System.Text.RegularExpressions.RegexOptions.Singleline);
            if (updated.Success)
            {
                explain.Parameters.AddWithValue("$name", updated.Groups[1].Value + "_fts_au");
                if ((long)explain.ExecuteScalar()! > 0)
                    return "SCAN the search table, in a trigger";
                explain.Parameters.Clear();
            }
            explain.CommandText = "EXPLAIN QUERY PLAN " + command.CommandText;
            foreach (DbParameter p in command.Parameters)
                explain.Parameters.Add(new SqliteParameter(p.ParameterName, p.Value));
            try
            {
                using var reader = explain.ExecuteReader();
                var lines = new List<string>();
                while (reader.Read())
                    lines.Add(reader.GetString(3));
                return string.Join(" | ", lines);
            }
            catch (SqliteException)
            {
                return "";   // several statements in one command (EF's own batches of writes by id)
            }
        }
    }

    private static string Id(string kind, string number) => $"printf('{kind}-0000-0000-0000-%012X', {number})";

    private static async Task FillDatabase(SqliteConnection connection, string root, Guid library)
    {
        var looseAlbum = $"(n % {LooseFolders})";
        var namedAlbum = $"({LooseFolders} + n % {Albums - LooseFolders})";
        var album = $"CASE WHEN n < {LooseFiles} THEN {looseAlbum} ELSE {namedAlbum} END";
        var artist = $"(CASE WHEN n < {LooseFiles} THEN n % {LooseArtists} ELSE {namedAlbum} % {Artists} END)";
        const string now = "'2024-01-01 00:00:00'";
        await using var fill = connection.CreateCommand();
        fill.CommandText = $"""
            CREATE TEMP TABLE Numbers AS WITH RECURSIVE c(n) AS (SELECT 0 UNION ALL SELECT n + 1 FROM c WHERE n < {Labels - 1}) SELECT n FROM c;
            INSERT INTO MusicLibraries (Id, AlbumJoinsPending, AlbumNamesPending, AlbumsWithoutName, CreatedAt, LastScan, LibraryPath, LooseFilesPending, ScanHeld, UpdatedAt, WatchForChanges)
                VALUES ('{library.ToString().ToUpperInvariant()}', 0, 0, 0, {now}, {now}, $root, 0, 0, {now}, 0);
            INSERT INTO RecordLabels (Id, Name, CreatedAt, UpdatedAt) SELECT {Id("AAAAAAAA", "n")}, 'Label ' || n, {now}, {now} FROM Numbers;
            INSERT INTO Genres (Id, Name, CreatedAt, UpdatedAt) SELECT {Id("BBBBBBBB", "n")}, 'Genre ' || n, {now}, {now} FROM Numbers;
            INSERT INTO Artists (Id, Name, SearchText, CreatedAt, UpdatedAt) SELECT {Id("CCCCCCCC", "n")}, 'Artist ' || n, 'artist ' || n, {now}, {now} FROM Numbers WHERE n < {Artists};
            INSERT INTO ArtistsWithRoles (Id, ArtistId, Role, CreatedAt, UpdatedAt) SELECT {Id("DDDDDDDD", "n")}, {Id("CCCCCCCC", "n")}, 0, {now}, {now} FROM Numbers WHERE n < {Artists};
            INSERT INTO AudioMetadata (Id, Bitrate, Codec, SampleRate, CreatedAt, UpdatedAt) VALUES ({Id("99999999", "0")}, 900, 'FLAC', 44100, {now}, {now});
            INSERT INTO Albums (Id, Name, GroupKey, IsCompilation, ReleaseYear, SearchText, Type, LabelId, CreatedAt, UpdatedAt)
                SELECT {Id("EEEEEEEE", "n")}, CASE WHEN n < {LooseFolders} THEN 'Folder ' || n ELSE 'Album ' || n END,
                    CASE WHEN n < {LooseFolders} THEN 'dir:' || lower($root) || '/folder ' || n ELSE 'aa:artist ' || (n % {Artists}) END, 0, 2000,
                    'album ' || n, 3, CASE WHEN n < {LooseFolders} THEN NULL ELSE {Id("AAAAAAAA", "n")} END, {now}, {now} FROM Numbers WHERE n < {Albums};
            INSERT INTO AudioFiles (Id, AudioMetadataId, FilePath, FileSizeInBytes, LibraryId, CreatedAt, UpdatedAt)
                SELECT {Id("FFFFFFFF", "n")}, {Id("99999999", "0")},
                    $root || CASE WHEN n < {LooseFiles} THEN '/Folder ' || {looseAlbum} || '/' || n || '.flac' ELSE '/Named/Album ' || {namedAlbum} || '/' || n || '.flac' END,
                    '20000', '{library.ToString().ToUpperInvariant()}', {now}, {now} FROM Numbers WHERE n < {Tracks};
            INSERT INTO Tracks (Id, AlbumId, AudioFileId, ArtistTag, DurationInSeconds, GenreId, OwnAlbumName, OwnAlbumTagged, OwnGroupKey, OwnIsCompilation, OwnLabelId, OwnReleaseYear, SearchText, SortIndex, Title, CreatedAt, UpdatedAt)
                SELECT {Id("77777777", "n")}, a.Id, {Id("FFFFFFFF", "n")}, 'Artist ' || {artist}, 200, {Id("BBBBBBBB", "n")}, a.Name, n >= {LooseFiles}, a.GroupKey, 0,
                    {Id("AAAAAAAA", "n")}, 2000, 'track ' || n, 0, 'Track ' || n, {now}, {now}
                FROM Numbers JOIN Albums a ON a.Id = printf('EEEEEEEE-0000-0000-0000-%012X', {album}) WHERE n < {Tracks};
            INSERT INTO ArtistWithRoleTrack (ArtistsId, TracksId, AppearanceOrder) SELECT {Id("DDDDDDDD", artist)}, {Id("77777777", "n")}, 0 FROM Numbers WHERE n < {Tracks};
            INSERT INTO TrackGenres (TrackId, GenreId, AppearanceOrder) SELECT {Id("77777777", "n")}, {Id("BBBBBBBB", "n")}, 0 FROM Numbers WHERE n < {Tracks};
            INSERT INTO AlbumArtistWithRole (AlbumsId, ArtistsId, AppearanceOrder)
                SELECT DISTINCT t.AlbumId, l.ArtistsId, 0 FROM Tracks t JOIN ArtistWithRoleTrack l ON l.TracksId = t.Id WHERE t.Id LIKE '77777777-%';
            """;
        fill.Parameters.AddWithValue("$root", root);
        await fill.ExecuteNonQueryAsync();
    }

    /// <summary>The loose files on disk: a few small ones, copied. One Unknown Album for each of their artists.</summary>
    private static async Task MakeFiles(string root)
    {
        var small = Directory.GetFiles(TestDataRepository.GetTestFolder("Neptune & Saturn - Rings - 2022 - FLAC"), "*.flac").MinBy(f => new FileInfo(f).Length)!;
        var models = Directory.CreateDirectory(Path.Combine(root, "models"));
        await Parallel.ForAsync(0, LooseArtists, new ParallelOptions { MaxDegreeOfParallelism = 2 }, async (i, _) =>
        {
            var file = Path.Combine(models.FullName, $"{i}.flac");
            File.Copy(small, file);
            var track = new ATL.Track(file) { Album = "", Artist = $"Artist {i}", AlbumArtist = "", Year = 2000 };
            track.EmbeddedPictures.Clear();
            await track.SaveAsync();
        });
        for (var n = 0; n < LooseFiles; n++)
        {
            var folder = Path.Combine(root, $"Folder {n % LooseFolders}");
            Directory.CreateDirectory(folder);
            File.Copy(Path.Combine(models.FullName, $"{n % LooseArtists}.flac"), Path.Combine(folder, $"{n}.flac"));
        }
        models.Delete(recursive: true);
    }

    [Fact]
    public async Task ALargeLibrary_ChangesInUnderAMinute_AndNoQueryPerFolderReadsAWholeTable()
    {
        var root = Directory.CreateTempSubdirectory("coral-speed-").FullName;
        try
        {
            await using var connection = new SqliteConnection("Data Source=:memory:");
            await connection.OpenAsync();
            var statements = new Statements();
            var database = new TestDatabase(options => options.UseSqlite(connection).AddInterceptors(statements));
            var libraryId = Guid.NewGuid();
            await MakeFiles(root);
            await FillDatabase(connection, root, libraryId);
            var library = await database.Context.MusicLibraries.AsNoTracking().SingleAsync(l => l.Id == libraryId);

            IndexerService Indexer() => new(database.Context, new SearchService(database.Context, Substitute.For<IFavoritedMappingHelper>()),
                Substitute.For<ILogger<IndexerService>>(),
                new ArtworkService(database.Context, Substitute.For<ILogger<ArtworkService>>()), Substitute.For<IEmbeddingService>());

            // The end of a scan with nothing new. The first one also tidies the made-up library
            async Task<TimeSpan> EndOfAScan()
            {
                var ending = Stopwatch.StartNew();
                await Indexer().FinalizeIndexing(library, CancellationToken.None);
                output.WriteLine($"The end of a scan with nothing new: {ending.Elapsed.TotalSeconds:F1} s");
                return ending.Elapsed;
            }
            await EndOfAScan();
            var before = await EndOfAScan();

            foreach (var choice in new[] { AlbumsWithoutName.UnknownAlbum, AlbumsWithoutName.FolderName })
            {
                var counting = Stopwatch.StartNew();
                var counts = (await Indexer().CountAlbums(libraryId))!;
                output.WriteLine($"Counted the albums in {counting.Elapsed.TotalSeconds:F1} s: {counts.Albums} now, {counts.AlbumsWithOtherChoice} with {choice}");
                await database.Context.MusicLibraries.Where(l => l.Id == libraryId).ExecuteUpdateAsync(set => set
                    .SetProperty(l => l.AlbumsWithoutName, choice).SetProperty(l => l.AlbumNamesPending, true));

                statements.All.Clear();
                statements.Listening = true;
                var changing = Stopwatch.StartNew();
                await foreach (var _ in Indexer().RegroupLooseFiles(library)) { }
                changing.Stop();
                statements.Listening = false;

                output.WriteLine($"{choice}: {changing.Elapsed.TotalSeconds:F1} s, {statements.All.Values.Sum(s => s.Runs)} queries");
                foreach (var (text, statement) in statements.All.OrderByDescending(s => s.Value.Time).Take(12))
                    output.WriteLine($"  {statement.Runs} x, {statement.Time.TotalMilliseconds:F0} ms: {text.ReplaceLineEndings(" ")[..Math.Min(text.Length, 260)]}\n    {statement.Plan}");
                Assert.False(await database.Context.MusicLibraries.Where(l => l.Id == libraryId).Select(l => l.AlbumNamesPending).SingleAsync());
                var albums = await database.Context.Tracks.Where(t => t.AudioFile.LibraryId == libraryId).Select(t => t.AlbumId).Distinct().CountAsync();
                Assert.Equal(counts.AlbumsWithOtherChoice, albums);
                Assert.Equal(Albums - LooseFolders + (choice == AlbumsWithoutName.UnknownAlbum ? LooseArtists : LooseFolders), albums);

                // json_each is the list of ids in the query itself
                var wholeTables = statements.All.Where(s => s.Value.Runs > Often)
                    .Where(s => s.Value.Plan.Split(" | ").Any(line => line.StartsWith("SCAN ") && !line.Contains("VIRTUAL TABLE") && !line.StartsWith("SCAN CONSTANT")))
                    .Select(s => $"{s.Value.Runs} x: {s.Key}\n{s.Value.Plan}").ToList();
                Assert.True(wholeTables.Count == 0, "Whole tables read again and again:\n" + string.Join("\n\n", wholeTables));
                // With the disk and a busy machine. Alone it takes a few seconds
                Assert.True(changing.Elapsed < TimeSpan.FromSeconds(60), $"{choice} took {changing.Elapsed}");
                var after = await EndOfAScan();
                Assert.True(after < 2 * before + TimeSpan.FromSeconds(5), $"A scan's end took {before} before the change and {after} after it");
            }
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
    }
}
