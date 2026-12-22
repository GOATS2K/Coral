using Coral.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>
/// A database a newer Coral migrated stops an older one before it opens it, and a database with data is copied to
/// backups/ before migrations change it (task 438: Desktop's updates and an older standalone server on one folder).
/// </summary>
public class DatabaseVersionTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("coral-db-version-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    private CoralDbContext Open() => new(new DbContextOptionsBuilder<CoralDbContext>()
        .UseSqlite($"Data Source={Path.Combine(_dir, "coral.db")}").Options);

    [Fact]
    public async Task AMigrationThisBuildDoesntKnowStopsIt()
    {
        await using (var db = Open())
        {
            await db.Database.MigrateAsync();
            await CoralServer.RefuseNewerDatabase(db); // its own migrations only: fine
            await db.Database.ExecuteSqlRawAsync(
                "INSERT INTO __EFMigrationsHistory (MigrationId, ProductVersion) VALUES ('29991231000000_FromANewerCoral', '11.0.1')");
        }
        await using (var db = Open())
        {
            var e = await Assert.ThrowsAsync<DatabaseTooNewException>(() => CoralServer.RefuseNewerDatabase(db));
            Assert.Equal(["29991231000000_FromANewerCoral"], e.Unknown);
            Assert.Equal("This music library was opened by a newer Coral. Update this server to use it.", DatabaseTooNewException.Line);
        }
    }

    [Fact]
    public async Task ADatabaseWithDataIsCopiedBeforeItsMigrations()
    {
        await using var db = Open();
        var migrations = db.Database.GetMigrations().ToList();
        // A new database: nothing to keep.
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance);
        Assert.False(Directory.Exists(Path.Combine(_dir, "backups")));

        await db.GetService<IMigrator>().MigrateAsync(migrations[^2]);
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance);
        var backup = Path.Combine(_dir, "backups", $"coral-before-{migrations[^2]}.db");
        Assert.True(File.Exists(backup));
        Assert.Equal([Path.GetFileName(backup)], Directory.GetFiles(Path.Combine(_dir, "backups")).Select(Path.GetFileName));

        // The copy is the database before: it has the older migrations only.
        await using (var copy = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite($"Data Source={backup}").Options))
            Assert.Equal(migrations[^2], (await copy.Database.GetAppliedMigrationsAsync()).Last());

        // Up to date: nothing more is copied.
        await db.Database.MigrateAsync();
        File.Delete(backup);
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "backups")));
    }
}
