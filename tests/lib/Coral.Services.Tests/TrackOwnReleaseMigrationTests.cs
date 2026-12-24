using Coral.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>TrackOwnReleaseFields fills each track's own release fields from the album it is on.</summary>
public class TrackOwnReleaseMigrationTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("coral-own-release-").FullName;

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch (IOException) { }
    }

    [Fact]
    public async Task ScannedTracks_TakeTheirAlbumsFields()
    {
        await using var db = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>()
            .UseSqlite($"Data Source={Path.Combine(_dir, "coral.db")}").Options);
        var migrations = db.Database.GetMigrations().ToList();
        var own = migrations.FindIndex(m => m.EndsWith("_TrackOwnReleaseFields"));
        await db.GetService<IMigrator>().MigrateAsync(migrations[own - 1]);

        var album = Guid.NewGuid();
        var track = Guid.NewGuid();
        await db.Database.OpenConnectionAsync();
        await db.Database.ExecuteSqlRawAsync("PRAGMA foreign_keys = OFF");
        await Insert(db, "Albums", new()
        {
            ["Id"] = album, ["Name"] = "Night Drive", ["ReleaseYear"] = 2001, ["DiscTotal"] = 1, ["TrackTotal"] = 9,
            ["GroupKey"] = "aa:lumen", ["AlbumArtistTag"] = "Lumen", ["IsCompilation"] = 1,
        });
        await Insert(db, "Tracks", new() { ["Id"] = track, ["AlbumId"] = album, ["Title"] = "One" });

        await db.Database.MigrateAsync();

        var row = await db.Tracks.AsNoTracking().SingleAsync(t => t.Id == track);
        Assert.Equal("Night Drive", row.OwnAlbumName);
        Assert.Equal(2001, row.OwnReleaseYear);
        Assert.Equal(1, row.OwnDiscTotal);
        Assert.Equal(9, row.OwnTrackTotal);
        Assert.Equal("aa:lumen", row.OwnGroupKey);
        Assert.Equal("Lumen", row.OwnAlbumArtistTag);
        Assert.True(row.OwnIsCompilation);
    }

    /// <summary>A row with these values, and a plain value in every other column that needs one.</summary>
    internal static async Task Insert(CoralDbContext db, string table, Dictionary<string, object> values)
    {
        var connection = db.Database.GetDbConnection();
        var columns = new List<(string Name, string Type, bool Required)>();
        await using (var info = connection.CreateCommand())
        {
            info.CommandText = $"PRAGMA table_info({table})";
            await using var reader = await info.ExecuteReaderAsync();
            while (await reader.ReadAsync())
                columns.Add((reader.GetString(1), reader.GetString(2), reader.GetInt32(3) == 1 && reader.IsDBNull(4)));
        }
        await using var insert = connection.CreateCommand();
        var names = new List<string>();
        foreach (var (name, type, required) in columns)
        {
            object? value = values.TryGetValue(name, out var given) ? given
                : !required ? null
                : type == "TEXT" ? (name.EndsWith("Id") ? Guid.NewGuid().ToString().ToUpperInvariant() : name.EndsWith("At") ? "2026-01-01 00:00:00" : "")
                : 0;
            if (value == null) continue;
            names.Add(name);
            var parameter = insert.CreateParameter();
            parameter.ParameterName = "$" + name;
            parameter.Value = value is Guid g ? g.ToString().ToUpperInvariant() : value;
            insert.Parameters.Add(parameter);
        }
        insert.CommandText = $"INSERT INTO {table} ({string.Join(", ", names)}) VALUES ({string.Join(", ", names.Select(n => "$" + n))})";
        await insert.ExecuteNonQueryAsync();
    }
}
