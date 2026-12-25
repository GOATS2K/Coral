using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <summary>
/// The triggers of AddFts5Search found a search row by its id. FTS5 has no index on it, so each changed row read the whole
/// search table. TrackSearchRows, AlbumSearchRows and ArtistSearchRows know the rowid of each search row, and the
/// triggers use that. It isn't the rowid of Tracks: with a Guid as its key, a VACUUM may give its rows new ones.
/// The search tables stay as they are, so search finds the same in the same order.
/// </summary>
public partial class _20261225134249_SearchRows : Migration
{
    private static readonly string[] Tables = ["Track", "Album", "Artist"];

    /// <summary>The tables and triggers, for a database that has the search tables. Tests make theirs with it too.</summary>
    public static IEnumerable<string> Create() => Tables.SelectMany(name => (string[])
    [
        $"CREATE TABLE {name}SearchRows (SearchRow INTEGER NOT NULL PRIMARY KEY, Id TEXT NOT NULL);",
        $"INSERT INTO {name}SearchRows (SearchRow, Id) SELECT rowid, id FROM {name}Search;",
        // Not unique: an old database may have two search rows for one id. A change of the id removes both, as before
        $"CREATE INDEX IX_{name}SearchRows_Id ON {name}SearchRows (Id);",
        .. Triggers(name, DeleteByRow(name), InsertWithRow(name)),
    ]);

    private static string DeleteByRow(string name) => $"""
        DELETE FROM {name}Search WHERE rowid IN (SELECT SearchRow FROM {name}SearchRows WHERE Id = old.Id);
        DELETE FROM {name}SearchRows WHERE Id = old.Id;
        """;

    private static string InsertWithRow(string name) => $"""
        INSERT INTO {name}SearchRows (Id) VALUES (new.Id);
        INSERT INTO {name}Search (rowid, id, search_text)
            SELECT max(SearchRow), new.Id, new.SearchText FROM {name}SearchRows WHERE Id = new.Id;
        """;

    private static string[] Triggers(string name, string delete, string insert) =>
    [
        $"DROP TRIGGER IF EXISTS {name}s_fts_ai;",
        $"DROP TRIGGER IF EXISTS {name}s_fts_ad;",
        $"DROP TRIGGER IF EXISTS {name}s_fts_au;",
        $"CREATE TRIGGER {name}s_fts_ai AFTER INSERT ON {name}s BEGIN\n{insert}\nEND;",
        $"CREATE TRIGGER {name}s_fts_ad AFTER DELETE ON {name}s BEGIN\n{delete}\nEND;",
        $"CREATE TRIGGER {name}s_fts_au AFTER UPDATE OF SearchText ON {name}s BEGIN\n{delete}\n{insert}\nEND;",
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var sql in Create())
            migrationBuilder.Sql(sql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var name in Tables)
        {
            // The triggers of AddFts5Search
            foreach (var sql in Triggers(name, $"DELETE FROM {name}Search WHERE id = old.Id;",
                         $"INSERT INTO {name}Search(id, search_text) VALUES (new.Id, new.SearchText);"))
                migrationBuilder.Sql(sql);
            migrationBuilder.Sql($"DROP TABLE {name}SearchRows;");
        }
    }
}
