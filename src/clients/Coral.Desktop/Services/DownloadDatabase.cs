using System.Text.Json;
using Coral.Desktop.Api;
using Microsoft.Data.Sqlite;

namespace Coral.Desktop.Services;

/// <summary>
/// The list of downloads in downloads.db: a row for each download, for each of its tracks and for each file that still
/// has to be deleted. A save writes only the rows that changed, so a finished track writes one, however long the list is.
/// </summary>
internal sealed class DownloadDatabase(string file)
{
    private const string Tables = """
        CREATE TABLE IF NOT EXISTS Downloads (Key TEXT PRIMARY KEY, Place INTEGER NOT NULL, Json TEXT NOT NULL) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS Tracks (Key TEXT NOT NULL, Place INTEGER NOT NULL, Json TEXT NOT NULL, PRIMARY KEY (Key, Place)) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS Deleting (Path TEXT PRIMARY KEY) WITHOUT ROWID;
        CREATE TABLE IF NOT EXISTS Rest (Id INTEGER PRIMARY KEY CHECK (Id = 1), Json TEXT NOT NULL);
        """;

    private sealed record TrackRow(string Key, DownloadEntry Entry);
    private sealed record Placed(DownloadItem Item, int Place);

    /// <summary>The list as the file has it. What didn't change since is the same object, which is how a save finds what did.</summary>
    private DownloadIndex _saved = new([]);

    /// <summary>The saved list, or null when nothing was ever saved here.</summary>
    public DownloadIndex? Load()
    {
        if (!File.Exists(file)) return null;
        using var db = Open();
        if (Read(db, "SELECT Json FROM Rest", r => Parse<DownloadIndex>(r.GetString(0))).SingleOrDefault() is not { } rest) return null;
        var tracks = Read(db, "SELECT Key, Json FROM Tracks ORDER BY Key, Place", r => new TrackRow(r.GetString(0), Parse<DownloadEntry>(r.GetString(1))))
            .ToLookup(t => t.Key, t => t.Entry);
        var items = Read(db, "SELECT Key, Json FROM Downloads ORDER BY Place DESC",
            r => Parse<DownloadItem>(r.GetString(1)) with { Entries = tracks[r.GetString(0)].ToList() });
        return _saved = rest with { Items = items, Deleting = Read(db, "SELECT Path FROM Deleting", r => r.GetString(0)) };
    }

    /// <summary>Writes what changed since the last save, all of it or nothing.</summary>
    /// <returns>The rows it wrote.</returns>
    public int Save(DownloadIndex index)
    {
        using var db = Open();
        using var transaction = db.BeginTransaction();
        var rows = 0;
        void Run(string sql, params object[] values)
        {
            using var command = db.CreateCommand();
            command.CommandText = sql;
            for (var i = 0; i < values.Length; i++) command.Parameters.AddWithValue($"${i + 1}", values[i]);
            rows += command.ExecuteNonQuery();
        }

        var before = _saved.Items.Select((item, i) => new Placed(item, _saved.Items.Count - i)).ToDictionary(d => d.Item.Key);
        for (var i = 0; i < index.Items.Count; i++)
        {
            // Counted from the oldest: a new download goes on top, and the others keep their place
            var item = index.Items[i];
            var place = index.Items.Count - i;
            before.Remove(item.Key, out var old);
            if (place != old?.Place || WithoutTracks(item) != WithoutTracks(old.Item))
                Run("INSERT OR REPLACE INTO Downloads VALUES ($1, $2, $3)", item.Key, place, Json(WithoutTracks(item)));
            if (ReferenceEquals(item.Entries, old?.Item.Entries)) continue;
            var was = old?.Item.Entries ?? [];
            for (var t = 0; t < item.Entries.Count; t++)
                if (t >= was.Count || !ReferenceEquals(item.Entries[t], was[t]))
                    Run("INSERT OR REPLACE INTO Tracks VALUES ($1, $2, $3)", item.Key, t, Json(item.Entries[t]));
            if (item.Entries.Count < was.Count) Run("DELETE FROM Tracks WHERE Key = $1 AND Place >= $2", item.Key, item.Entries.Count);
        }
        foreach (var key in before.Keys)
        {
            Run("DELETE FROM Downloads WHERE Key = $1", key);
            Run("DELETE FROM Tracks WHERE Key = $1", key);
        }

        var gone = (_saved.Deleting ?? []).ToHashSet();
        var going = index.Deleting ?? [];
        foreach (var path in going)
            if (!gone.Remove(path)) Run("INSERT OR IGNORE INTO Deleting VALUES ($1)", path);
        foreach (var path in gone) Run("DELETE FROM Deleting WHERE Path = $1", path);

        Run("INSERT OR REPLACE INTO Rest VALUES (1, $1)", Json(index with { Items = [], Deleting = null }));
        transaction.Commit();
        // A copy: the list changes its own
        _saved = index with { Items = index.Items.ToList(), Deleting = going.ToList() };
        return rows;
    }

    private static DownloadItem WithoutTracks(DownloadItem item) => item with { Entries = Array.Empty<DownloadEntry>() };

    private SqliteConnection Open()
    {
        // Not kept open: the file is free between two saves
        var db = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = file, Pooling = false }.ToString());
        try
        {
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = Tables;
            command.ExecuteNonQuery();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    private static List<T> Read<T>(SqliteConnection db, string sql, Func<SqliteDataReader, T> row)
    {
        using var command = db.CreateCommand();
        command.CommandText = sql;
        using var reader = command.ExecuteReader();
        List<T> rows = [];
        while (reader.Read()) rows.Add(row(reader));
        return rows;
    }

    private static string Json<T>(T value) => JsonSerializer.Serialize(value, CoralApi.Json);
    private static T Parse<T>(string json) => JsonSerializer.Deserialize<T>(json, CoralApi.Json) ?? throw new JsonException("null");
}
