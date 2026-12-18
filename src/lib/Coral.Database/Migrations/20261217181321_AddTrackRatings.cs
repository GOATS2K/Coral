using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261217181321_AddTrackRatings : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "TrackRatings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                Rating = table.Column<int>(type: "INTEGER", nullable: false),
                Source = table.Column<int>(type: "INTEGER", nullable: false),
                SeedTrackId = table.Column<Guid>(type: "TEXT", nullable: true),
                SeedPlaylistId = table.Column<Guid>(type: "TEXT", nullable: true),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TrackRatings", x => x.Id);
                table.ForeignKey(
                    name: "FK_TrackRatings_Playlists_SeedPlaylistId",
                    column: x => x.SeedPlaylistId,
                    principalTable: "Playlists",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_TrackRatings_Tracks_SeedTrackId",
                    column: x => x.SeedTrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_TrackRatings_Tracks_TrackId",
                    column: x => x.TrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_TrackRatings_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_TrackRatings_SeedPlaylistId",
            table: "TrackRatings",
            column: "SeedPlaylistId");

        migrationBuilder.CreateIndex(
            name: "IX_TrackRatings_SeedTrackId",
            table: "TrackRatings",
            column: "SeedTrackId");

        migrationBuilder.CreateIndex(
            name: "IX_TrackRatings_TrackId",
            table: "TrackRatings",
            column: "TrackId");

        migrationBuilder.CreateIndex(
            name: "IX_TrackRatings_UserId_TrackId_SeedPlaylistId",
            table: "TrackRatings",
            columns: new[] { "UserId", "TrackId", "SeedPlaylistId" },
            unique: true,
            filter: "SeedPlaylistId IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_TrackRatings_UserId_TrackId_SeedTrackId",
            table: "TrackRatings",
            columns: new[] { "UserId", "TrackId", "SeedTrackId" },
            unique: true,
            filter: "SeedTrackId IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "IX_TrackRatings_UserId_UpdatedAt",
            table: "TrackRatings",
            columns: new[] { "UserId", "UpdatedAt" });
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "TrackRatings");
    }
}
