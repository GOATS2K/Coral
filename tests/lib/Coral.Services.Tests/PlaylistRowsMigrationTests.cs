using Coral.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>PlaylistRowsOutliveTracks builds PlaylistTracks again: every row stays, and stays when its track goes.</summary>
public class PlaylistRowsMigrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("coral-playlist-rows-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public async Task ExistingRowsStay_AndOutliveTheirTrack_ButNotTheirPlaylist()
    {
        await using var db = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, "coral.db")}").Options);
        var migrations = db.Database.GetMigrations().ToList();
        await db.GetService<IMigrator>().MigrateAsync(migrations[migrations.FindIndex(m => m.EndsWith("_PlaylistRowsOutliveTracks")) - 1]);
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = 0");   // rows without their album and file
        var (list, track) = (Guid.NewGuid(), Guid.NewGuid());
        await TrackOwnReleaseMigrationTests.Insert(db, "Playlists", new() { ["Id"] = list, ["Name"] = "Late night" });
        await TrackOwnReleaseMigrationTests.Insert(db, "Tracks", new() { ["Id"] = track });
        foreach (var position in new[] { 0, 1 })
            await TrackOwnReleaseMigrationTests.Insert(db, "PlaylistTracks", new() { ["PlaylistId"] = list, ["TrackId"] = track, ["Position"] = position });

        await db.Database.MigrateAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = 1");

        await db.Tracks.Where(t => t.Id == track).ExecuteDeleteAsync();
        Assert.Equal([0, 1], await db.PlaylistTracks.Where(p => p.PlaylistId == list && p.TrackId == track).OrderBy(p => p.Position).Select(p => p.Position).ToListAsync());
        await db.Playlists.Where(p => p.Id == list).ExecuteDeleteAsync();
        Assert.Empty(await db.PlaylistTracks.ToListAsync());
    }
}
