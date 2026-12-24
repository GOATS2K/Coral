using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261224153005_AlbumRedirectTracks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "GroupedBy",
            table: "Tracks",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "TrackIds",
            table: "AlbumRedirects",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<Guid>(
            name: "TrackId",
            table: "AlbumMoves",
            type: "TEXT",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.CreateIndex(
            name: "IX_Albums_GroupKey",
            table: "Albums",
            column: "GroupKey");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_Albums_GroupKey",
            table: "Albums");

        migrationBuilder.DropColumn(
            name: "GroupedBy",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "TrackIds",
            table: "AlbumRedirects");

        migrationBuilder.DropColumn(
            name: "TrackId",
            table: "AlbumMoves");
    }
}
