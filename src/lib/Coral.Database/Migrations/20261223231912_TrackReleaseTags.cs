using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261223231912_TrackReleaseTags : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "OwnCatalogNumber",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "OwnLabelId",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OwnReleaseDate",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "OwnUpc",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "ReleaseDate",
            table: "Albums",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_Tracks_OwnLabelId",
            table: "Tracks",
            column: "OwnLabelId");

        migrationBuilder.AddForeignKey(
            name: "FK_Tracks_RecordLabels_OwnLabelId",
            table: "Tracks",
            column: "OwnLabelId",
            principalTable: "RecordLabels",
            principalColumn: "Id");

        // Until their tags are read again (the data migration ReadReleaseTags), tracks hold their album's values, so
        // a track whose file can't be read leaves its album as it is
        migrationBuilder.Sql("UPDATE Albums SET ReleaseDate = printf('%04d', ReleaseYear) WHERE ReleaseYear > 0;");
        migrationBuilder.Sql("""
            UPDATE Tracks SET
                OwnLabelId = (SELECT a.LabelId FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnCatalogNumber = (SELECT a.CatalogNumber FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnUpc = (SELECT a.Upc FROM Albums a WHERE a.Id = Tracks.AlbumId),
                OwnReleaseDate = (SELECT a.ReleaseDate FROM Albums a WHERE a.Id = Tracks.AlbumId);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_Tracks_RecordLabels_OwnLabelId",
            table: "Tracks");

        migrationBuilder.DropIndex(
            name: "IX_Tracks_OwnLabelId",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnCatalogNumber",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnLabelId",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnReleaseDate",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "OwnUpc",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "ReleaseDate",
            table: "Albums");
    }
}
