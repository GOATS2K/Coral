using Coral.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>TrackReleaseTags: tracks take their album's values until their tags are read, and search keeps working.</summary>
public class TrackReleaseTagsMigrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("coral-release-tags-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public async Task TracksTakeTheirAlbumsValues_AndTrackSearchStillFollowsTheirSearchText()
    {
        await using var db = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, "coral.db")}").Options);
        var migrations = db.Database.GetMigrations().ToList();
        var index = migrations.FindIndex(m => m.EndsWith("_TrackReleaseTags"));
        await db.GetService<IMigrator>().MigrateAsync(migrations[index - 1]);

        var label = Guid.NewGuid();
        var album = Guid.NewGuid();
        var track = Guid.NewGuid();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        await TrackOwnReleaseMigrationTests.Insert(db, "RecordLabels", new() { ["Id"] = label, ["Name"] = "Moon Records" });
        await TrackOwnReleaseMigrationTests.Insert(db, "Albums", new()
        {
            ["Id"] = album, ["Name"] = "Orbits", ["ReleaseYear"] = 2021, ["LabelId"] = label, ["CatalogNumber"] = "MOON-001",
        });
        await TrackOwnReleaseMigrationTests.Insert(db, "Tracks", new() { ["Id"] = track, ["AlbumId"] = album, ["Title"] = "One", ["SearchText"] = "one" });

        await db.Database.MigrateAsync();

        var row = await db.Tracks.AsNoTracking().SingleAsync(t => t.Id == track);
        Assert.Equal(label, row.OwnLabelId);
        Assert.Equal("MOON-001", row.OwnCatalogNumber);
        Assert.Null(row.OwnUpc);
        Assert.Equal("2021", row.OwnReleaseDate);
        Assert.Equal("2021", (await db.Albums.AsNoTracking().SingleAsync(a => a.Id == album)).ReleaseDate);

        // SQLite built Tracks again for the label's foreign key: its search triggers are back
        await db.Tracks.Where(t => t.Id == track).ExecuteUpdateAsync(set => set.SetProperty(t => t.SearchText, "one moon records"));
        var found = await db.Database.SqlQueryRaw<string>("SELECT id AS Value FROM TrackSearch WHERE TrackSearch MATCH 'moon'").ToListAsync();
        Assert.Equal([track.ToString().ToUpperInvariant()], found.Select(f => f.ToUpperInvariant()));
    }
}
