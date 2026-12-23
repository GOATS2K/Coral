namespace Coral.Database;

/// <summary>
/// A number SQLite raises on every change the Tracks list sorts or finds on: a track added, removed, renamed or moved
/// to another album, an album renamed, an artist renamed, a credit added or removed. Triggers raise it, so every way
/// of writing (EF, ExecuteUpdate, bulk inserts) counts. The server keeps the list's keys in memory until it changes.
/// </summary>
public static class TrackListVersion
{
    public const string Read = "SELECT Version AS Value FROM TrackListVersion WHERE Id = 1";

    private const string Bump = "UPDATE TrackListVersion SET Version = Version + 1 WHERE Id = 1;";

    private static readonly string[] Triggers =
    [
        "Tracks_list_ai AFTER INSERT ON Tracks",
        "Tracks_list_ad AFTER DELETE ON Tracks",
        "Tracks_list_au AFTER UPDATE OF Title, AlbumId, DurationInSeconds ON Tracks",
        "Albums_list_au AFTER UPDATE OF Name ON Albums",
        "Artists_list_au AFTER UPDATE OF Name ON Artists",
        "ArtistsWithRoles_list_au AFTER UPDATE OF ArtistId, Role ON ArtistsWithRoles",
        "ArtistWithRoleTrack_list_ai AFTER INSERT ON ArtistWithRoleTrack",
        "ArtistWithRoleTrack_list_ad AFTER DELETE ON ArtistWithRoleTrack",
        "ArtistWithRoleTrack_list_au AFTER UPDATE ON ArtistWithRoleTrack",
    ];

    /// <summary>The table, its one row and the triggers.</summary>
    public static IEnumerable<string> Create() =>
    [
        "CREATE TABLE IF NOT EXISTS TrackListVersion (Id INTEGER NOT NULL PRIMARY KEY, Version INTEGER NOT NULL);",
        "INSERT OR IGNORE INTO TrackListVersion (Id, Version) VALUES (1, 0);",
        .. Triggers.Select(t => $"CREATE TRIGGER IF NOT EXISTS {t} BEGIN {Bump} END;"),
    ];

    public static IEnumerable<string> Drop() =>
    [
        .. Triggers.Select(t => $"DROP TRIGGER IF EXISTS {t.Split(' ')[0]};"),
        "DROP TABLE IF EXISTS TrackListVersion;",
    ];
}
