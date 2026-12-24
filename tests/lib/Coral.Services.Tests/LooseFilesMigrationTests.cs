using Coral.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>LooseFilesPending marks every library scanned so far, so its next scan reads its loose files again.</summary>
public class LooseFilesMigrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("coral-loose-files-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public async Task ExistingLibraries_AreMarked_NewOnesAreNot()
    {
        await using var db = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, "coral.db")}").Options);
        var migrations = db.Database.GetMigrations().ToList();
        var loose = migrations.FindIndex(m => m.EndsWith("_LooseFilesPending"));
        await db.GetService<IMigrator>().MigrateAsync(migrations[loose - 1]);

        var existing = Guid.NewGuid();
        await db.Database.OpenConnectionAsync();
        await TrackOwnReleaseMigrationTests.Insert(db, "MusicLibraries", new() { ["Id"] = existing, ["LibraryPath"] = "/music" });

        await db.Database.MigrateAsync();

        Assert.True(await db.MusicLibraries.Where(l => l.Id == existing).Select(l => l.LooseFilesPending).SingleAsync());
        var added = new Coral.Database.Models.MusicLibrary { Id = Guid.NewGuid(), LibraryPath = "/other", AudioFiles = [] };
        db.MusicLibraries.Add(added);
        await db.SaveChangesAsync();
        Assert.False(await db.MusicLibraries.Where(l => l.Id == added.Id).Select(l => l.LooseFilesPending).SingleAsync());
    }
}
