using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261223183908_TrackOwnReleaseFields : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "OwnAlbumArtistTag",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OwnAlbumName",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "OwnAlbumTagged",
            table: "Tracks",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "OwnDiscTotal",
            table: "Tracks",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OwnGroupKey",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "OwnIsCompilation",
            table: "Tracks",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "OwnReleaseYear",
            table: "Tracks",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "OwnTrackTotal",
            table: "Tracks",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<bool>(
            name: "AlbumJoinsPending",
            table: "MusicLibraries",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        // Every album so far is the one its tracks' own tags make (no joined albums exist yet): copy its fields.
        // OwnAlbumTagged stays null: AlbumJoins tells untagged files from their path and tags.
        migrationBuilder.Sql("""
            UPDATE Tracks SET
                OwnAlbumName = (SELECT a.Name FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnReleaseYear = (SELECT a.ReleaseYear FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnDiscTotal = (SELECT a.DiscTotal FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnTrackTotal = (SELECT a.TrackTotal FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnGroupKey = (SELECT a.GroupKey FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnAlbumArtistTag = (SELECT a.AlbumArtistTag FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnIsCompilation = COALESCE((SELECT a.IsCompilation FROM Albums a WHERE a.Id = Tracks.AlbumId), 0);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "OwnAlbumArtistTag",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnAlbumName",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnAlbumTagged",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnDiscTotal",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnGroupKey",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnIsCompilation",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnReleaseYear",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnTrackTotal",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "AlbumJoinsPending",
            table: "MusicLibraries");
    }
}
