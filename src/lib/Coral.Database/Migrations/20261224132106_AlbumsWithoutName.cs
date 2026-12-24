using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261224132106_AlbumsWithoutName : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "AlbumNamesPending",
            table: "MusicLibraries",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<int>(
            name: "AlbumsWithoutName",
            table: "MusicLibraries",
            type: "INTEGER",
            nullable: false,
            defaultValue: 0);

        migrationBuilder.AddColumn<DateTime>(
            name: "AlbumAddedAt",
            table: "AlbumRedirects",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "FavoritedBy",
            table: "AlbumRedirects",
            type: "TEXT",
            nullable: true);

        migrationBuilder.CreateTable(
            name: "AlbumMoves",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                FromAlbumId = table.Column<Guid>(type: "TEXT", nullable: false),
                ToAlbumId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AlbumMoves", x => x.Id);
            });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AlbumMoves");

        migrationBuilder.DropColumn(
            name: "AlbumNamesPending",
            table: "MusicLibraries");

        migrationBuilder.DropColumn(
            name: "AlbumsWithoutName",
            table: "MusicLibraries");

        migrationBuilder.DropColumn(
            name: "AlbumAddedAt",
            table: "AlbumRedirects");

        migrationBuilder.DropColumn(
            name: "FavoritedBy",
            table: "AlbumRedirects");
    }
}
