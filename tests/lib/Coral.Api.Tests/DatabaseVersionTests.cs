using Coral.Database;
using Coral.Database.Models;
using Coral.Services.DataMigrations;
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
        Assert.Equal([Path.GetFileName(backup)], Directory.GetFiles(Path.Combine(_dir, "backups"), "*.db").Select(Path.GetFileName));

        // The copy is the database before: it has the older migrations only. No pool: a pooled connection keeps the file
        // open, and Windows can't delete an open file (below).
        await using (var copy = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite($"Data Source={backup};Pooling=False").Options))
            Assert.Equal(migrations[^2], (await copy.Database.GetAppliedMigrationsAsync()).Last());

        // The data migrations still to run then are listed next to it
        Assert.Equal(DataMigrationRunner.Discover().Select(m => m.Id).Order(StringComparer.Ordinal), File.ReadAllLines(backup + ".pending"));

        // Up to date: nothing more is copied.
        await db.Database.MigrateAsync();
        File.Delete(backup);
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "backups"), "*.db"));
    }

    [Fact]
    public async Task ADataMigrationNotRunYetIsCopiedBeforeToo()
    {
        await using var db = Open();
        await db.Database.MigrateAsync();
        string[] build = ["2026_01_01_01_Older", "2026_02_01_01_Newer"];
        // A new database (no tracks, nothing recorded): nothing to keep
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, dataMigrations: build);
        Assert.False(Directory.Exists(Path.Combine(_dir, "backups")));

        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO DataMigrations (Id, AppliedAt, DurationMs, AppVersion) VALUES ('2026_01_01_01_Older', '2026-01-01', 0, '1')");
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, dataMigrations: build);
        var backup = Path.Combine(_dir, "backups", "coral-before-2026_02_01_01_Newer.db");
        Assert.Equal([Path.GetFileName(backup)], Directory.GetFiles(Path.Combine(_dir, "backups"), "*.db").Select(Path.GetFileName));

        // All of them had: no copy
        File.Delete(backup);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO DataMigrations (Id, AppliedAt, DurationMs, AppVersion) VALUES ('2026_02_01_01_Newer', '2026-01-01', 0, '1')");
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, dataMigrations: build);
        Assert.Empty(Directory.GetFiles(Path.Combine(_dir, "backups"), "*.db"));

        // A data migration that failed or was stopped: the next start keeps the copy from before it, also after one of
        // several ran
        string[] three = ["2026_01_01_01_Older", "2026_02_01_01_Newer", "2026_03_01_01_Third"];
        await db.Database.ExecuteSqlRawAsync("DELETE FROM DataMigrations WHERE Id = '2026_02_01_01_Newer'");
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, dataMigrations: three);
        Assert.True(File.Exists(backup));
        var made = File.GetLastWriteTimeUtc(backup);
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO DataMigrations (Id, AppliedAt, DurationMs, AppVersion) VALUES ('2026_02_01_01_Newer', '2026-01-01', 0, '1')");
        File.SetLastWriteTimeUtc(backup, made.AddHours(-1));
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, dataMigrations: three);
        Assert.Equal([Path.GetFileName(backup)], Directory.GetFiles(Path.Combine(_dir, "backups"), "*.db").Select(Path.GetFileName));
        Assert.Equal(made.AddHours(-1), File.GetLastWriteTimeUtc(backup));
        // A data migration that wasn't pending then gets a new copy, and the old one goes
        string[] four = [.. three, "2026_04_01_01_Fourth"];
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO DataMigrations (Id, AppliedAt, DurationMs, AppVersion) VALUES ('2026_03_01_01_Third', '2026-01-01', 0, '1')");
        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, dataMigrations: four);
        Assert.Equal(["coral-before-2026_04_01_01_Fourth.db"], Directory.GetFiles(Path.Combine(_dir, "backups"), "*.db").Select(Path.GetFileName));
        Assert.False(File.Exists(backup + ".pending"));
        foreach (var copy in Directory.GetFiles(Path.Combine(_dir, "backups"))) File.Delete(copy);

        // No space: it stops, as before a schema migration
        await db.Database.ExecuteSqlRawAsync("DELETE FROM DataMigrations WHERE Id = '2026_02_01_01_Newer'");
        await Assert.ThrowsAsync<DatabaseBackupException>(() =>
            CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, _ => 1000, build));
    }

    [Fact]
    public async Task ASaveInANewDatabaseStaysWhileSomethingReadsIt()
    {
        await using var db = Open();
        await CoralServer.Migrate(db, NullLogger.Instance);

        await using var other = new SqliteConnection($"Data Source={Path.Combine(_dir, "coral.db")}");
        await other.OpenAsync();
        await using var command = other.CreateCommand();
        command.CommandText = "SELECT MigrationId FROM __EFMigrationsHistory";
        await using (var reader = await command.ExecuteReaderAsync())
        {
            await reader.ReadAsync();
            db.Users.Add(new User { Username = "owner", PasswordHash = "", Role = UserRole.Admin });
            await db.SaveChangesAsync();
        }

        await using var again = Open();
        Assert.Equal("owner", (await again.Users.SingleAsync()).Username);
    }

    [Fact]
    public async Task TheLockOfAKilledMigrationIsRemoved()
    {
        await using var db = Open();
        await CoralServer.RemoveLeftoverMigrationLock(db); // a new database has no such table
        var migrations = db.Database.GetMigrations().ToList();
        await db.GetService<IMigrator>().MigrateAsync(migrations[^2]);
        await db.Database.ExecuteSqlRawAsync("INSERT INTO __EFMigrationsLock (Id, Timestamp) VALUES (1, '2026-12-25 00:00:00')");

        await CoralServer.RemoveLeftoverMigrationLock(db);

        // Without that it waits for the lock until this cancels it
        using var tooLong = new CancellationTokenSource(TimeSpan.FromMinutes(1));
        await db.Database.MigrateAsync(tooLong.Token);
        Assert.Empty(await db.Database.GetPendingMigrationsAsync());
    }

    [Fact]
    public async Task NoSpaceForTheCopyStopsBeforeTheMigration()
    {
        await using var db = Open();
        var migrations = db.Database.GetMigrations().ToList();
        await db.GetService<IMigrator>().MigrateAsync(migrations[^2]);
        // An older copy stays when no new one could be made.
        var folder = Directory.CreateDirectory(Path.Combine(_dir, "backups")).FullName;
        File.WriteAllText(Path.Combine(folder, "coral-before-older.db"), "older");

        var e = await Assert.ThrowsAsync<DatabaseBackupException>(() => CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance, _ => 1000));
        Assert.Equal("There is not enough space to back up the database. Free some space and start Coral again.", e.Line);
        Assert.Contains("1000 bytes free", e.Detail);
        Assert.DoesNotContain(e.Line, e.Detail);
        Assert.Equal(["coral-before-older.db"], Directory.GetFiles(folder).Select(Path.GetFileName));
        Assert.Equal(migrations[^2], (await db.Database.GetAppliedMigrationsAsync()).Last());
    }

    [Fact]
    public async Task TheCopyHasWhatIsStillInTheWal()
    {
        var file = Path.Combine(_dir, "coral.db");
        await using var db = Open();
        var migrations = db.Database.GetMigrations().ToList();
        await db.GetService<IMigrator>().MigrateAsync(migrations[^2]);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL; PRAGMA wal_autocheckpoint=0;");
        await db.Database.ExecuteSqlRawAsync("CREATE TABLE Kept (Value TEXT); INSERT INTO Kept VALUES ('in the WAL');");
        Assert.True(new FileInfo(file + "-wal").Length > 0);

        await CoralServer.BackUpBeforeMigrating(db, NullLogger.Instance);
        await using var copy = new SqliteConnection($"Data Source={Path.Combine(_dir, "backups", $"coral-before-{migrations[^2]}.db")};Pooling=False");
        await copy.OpenAsync();
        await using var read = copy.CreateCommand();
        read.CommandText = "SELECT Value FROM Kept";
        Assert.Equal("in the WAL", await read.ExecuteScalarAsync());
    }
}
