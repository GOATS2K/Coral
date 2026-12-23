using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261223195533_AddAlbumRedirects : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "AlbumRedirects",
            columns: table => new
            {
                FromAlbumId = table.Column<Guid>(type: "TEXT", nullable: false),
                ToAlbumId = table.Column<Guid>(type: "TEXT", nullable: false),
                Name = table.Column<string>(type: "TEXT", nullable: false),
                ReleaseYear = table.Column<int>(type: "INTEGER", nullable: true),
                DiscTotal = table.Column<int>(type: "INTEGER", nullable: true),
                TrackTotal = table.Column<int>(type: "INTEGER", nullable: true),
                GroupKey = table.Column<string>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_AlbumRedirects", x => x.FromAlbumId);
            });

        migrationBuilder.CreateIndex(
            name: "IX_AlbumRedirects_ToAlbumId",
            table: "AlbumRedirects",
            column: "ToAlbumId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "AlbumRedirects");
    }
}
