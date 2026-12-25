using Coral.Database;
using Coral.Services.Helpers;
using Coral.Services.Indexer;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>A drive with 40,000 tracks inside a music folder is unplugged: more ids than SQLite takes as parameters.</summary>
public class LargeDriveTests : IDisposable
{
    private const int Tracks = 40_000;
    private const int Albums = 4_000;
    private readonly string _dir = Directory.CreateTempSubdirectory("coral-large-drive-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private static string Id(string kind, string n) => $"'{kind}-0000-4000-8000-' || printf('%012X', {n})";

    /// <summary>Each play was recommended from a track far away in the list, which is written down in another part of it.</summary>
    private static readonly string Seed = $"(n * 7919 + 1) % {Tracks}";

    [Fact]
    public async Task EveryTrackIsRemembered_AndGetsItsPlayBack()
    {
        var options = new DbContextOptionsBuilder<CoralDbContext>().UseSqlite($"Data Source={Path.Combine(_dir, "coral.db")}").Options;
        await using var db = new CoralDbContext(options);
        await db.Database.MigrateAsync();
        var music = Directory.CreateDirectory(Path.Combine(_dir, "music")).FullName;
        await File.WriteAllTextAsync(Path.Combine(music, "stays.flac"), "");
        var (user, list) = (Guid.NewGuid(), Guid.NewGuid());
        var library = new Database.Models.MusicLibrary { Id = Guid.NewGuid(), LibraryPath = music, AudioFiles = [], LastScan = DateTime.UtcNow };
        db.Users.Add(new() { Id = user, Username = "owner", PasswordHash = "" });
        db.MusicLibraries.Add(library);
        db.Playlists.Add(new() { Id = list, Name = "Late night", Description = "", UserId = user, Tracks = [] });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
        var tracks = $"""
            INSERT INTO Albums (Id, Name, GroupKey, IsCompilation, SearchText) SELECT {Id("EEEEEEEE", "n")}, 'Album ' || n, 'k' || n, 0, '' FROM N WHERE n < {Albums};
            INSERT INTO AudioFiles (Id, FilePath, FileSizeInBytes, AudioMetadataId, LibraryId)
                SELECT {Id("AAAAAAAA", "n")}, '{music}/usb/' || n || '.flac', '1000', {Id("99999999", "0")}, '{library.Id.ToString().ToUpperInvariant()}' FROM N;
            INSERT INTO Tracks (Id, Title, SearchText, SortIndex, DurationInSeconds, OwnIsCompilation, AlbumId, AudioFileId)
                SELECT {Id("BBBBBBBB", "n")}, 'Track ' || n, '', 0, 200, 0, {Id("EEEEEEEE", $"n % {Albums}")}, {Id("AAAAAAAA", "n")} FROM N;
            """;
        await db.Database.ExecuteSqlRawAsync($"""
            CREATE TABLE N AS WITH RECURSIVE x(n) AS (SELECT 0 UNION ALL SELECT n + 1 FROM x WHERE n < {Tracks - 1}) SELECT n FROM x;
            INSERT INTO AudioMetadata (Id, Bitrate, Codec, SampleRate) VALUES ({Id("99999999", "0")}, 900, 'FLAC', 44100);
            {tracks}
            INSERT INTO TrackPlays (Id, UserId, TrackId, PlayedAt, SeedTrackId) SELECT {Id("FFFFFFFF", "n")}, '{user.ToString().ToUpperInvariant()}', {Id("BBBBBBBB", "n")}, '2026-05-01 12:00:00', {Id("BBBBBBBB", Seed)} FROM N;
            INSERT INTO PlaylistTracks (Id, PlaylistId, TrackId, Position) SELECT {Id("CCCCCCCC", "n")}, '{list.ToString().ToUpperInvariant()}', {Id("BBBBBBBB", "n")}, n FROM N;
            """);
        var (artwork, embeddings) = (Substitute.For<IArtworkService>(), Substitute.For<IEmbeddingService>());
        var indexer = new IndexerService(db, null!, NullLogger<IndexerService>.Instance, artwork, embeddings);

        await foreach (var _ in indexer.IndexDirectoryGroups(AsyncEnumerable.Empty<DirectoryGroup>(), library, CancellationToken.None)) { }
        await indexer.FinalizeIndexing(library, CancellationToken.None);
        Assert.Equal((0, Tracks, Albums), (await db.Tracks.CountAsync(), await db.RememberedTracks.CountAsync(), await db.RememberedAlbums.CountAsync()));
        Assert.Equal(Tracks, (await GoneTracks.Of(db, list)).Count);

        await db.Database.ExecuteSqlRawAsync(tracks);
        var memory = new TrackMemory(db, artwork, embeddings, NullLogger.Instance);
        await memory.Recall();
        await memory.RecallAlbumsAndArtists();
        Assert.Equal((Tracks, 0, 0), (await db.TrackPlays.CountAsync(), await db.RememberedTracks.CountAsync(), await db.RememberedAlbums.CountAsync()));
        Assert.Empty(await GoneTracks.Of(db, list));
        Assert.Equal(Tracks, await db.Database.SqlQueryRaw<int>(
            $"SELECT count(*) AS Value FROM N JOIN TrackPlays p ON p.TrackId = {Id("BBBBBBBB", "n")} WHERE p.SeedTrackId = {Id("BBBBBBBB", Seed)}").SingleAsync());
    }
}
