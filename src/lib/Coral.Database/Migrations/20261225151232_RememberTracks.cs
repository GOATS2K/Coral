using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261225151232_RememberTracks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "Removing",
            table: "MusicLibraries",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "RememberedAlbums",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                ReleaseYear = table.Column<int>(type: "INTEGER", nullable: true),
                DiscTotal = table.Column<int>(type: "INTEGER", nullable: true),
                TrackTotal = table.Column<int>(type: "INTEGER", nullable: true),
                GroupKey = table.Column<string>(type: "TEXT", nullable: true),
                TrackIds = table.Column<string>(type: "TEXT", nullable: false),
                FavoritedBy = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RememberedAlbums", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RememberedArtists",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                FavoritedBy = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RememberedArtists", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RememberedTagOverrides",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false),
                Value = table.Column<string>(type: "TEXT", nullable: true),
                FileValue = table.Column<string>(type: "TEXT", nullable: true),
                WritePending = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RememberedTagOverrides", x => x.Id);
            });

        migrationBuilder.CreateTable(
            name: "RememberedTracks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                FilePath = table.Column<string>(type: "TEXT", nullable: false),
                FileSizeInBytes = table.Column<decimal>(type: "TEXT", nullable: false),
                FileWrittenAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                DurationInSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                FileTitle = table.Column<string>(type: "TEXT", nullable: true),
                FileArtist = table.Column<string>(type: "TEXT", nullable: true),
                Title = table.Column<string>(type: "TEXT", nullable: false),
                Artist = table.Column<string>(type: "TEXT", nullable: false),
                FileGone = table.Column<bool>(type: "INTEGER", nullable: false),
                Analysis = table.Column<string>(type: "TEXT", nullable: false),
                Plays = table.Column<string>(type: "TEXT", nullable: false),
                HiddenBy = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_RememberedTracks", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_RememberedTagOverrides_TrackId",
            table: "RememberedTagOverrides",
            column: "TrackId");

        migrationBuilder.CreateIndex(
            name: "IX_RememberedTracks_FilePath",
            table: "RememberedTracks",
            column: "FilePath");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "RememberedAlbums");

        migrationBuilder.DropTable(
            name: "RememberedArtists");

        migrationBuilder.DropTable(
            name: "RememberedTagOverrides");

        migrationBuilder.DropTable(
            name: "RememberedTracks");

        migrationBuilder.DropColumn(
            name: "Removing",
            table: "MusicLibraries");
    }
}
