using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations
{
    /// <inheritdoc />
    public partial class TrackPlayPlaylist : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PlaylistId",
                table: "TrackPlays",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_TrackPlays_PlaylistId",
                table: "TrackPlays",
                column: "PlaylistId");

            migrationBuilder.AddForeignKey(
                name: "FK_TrackPlays_Playlists_PlaylistId",
                table: "TrackPlays",
                column: "PlaylistId",
                principalTable: "Playlists",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_TrackPlays_Playlists_PlaylistId",
                table: "TrackPlays");

            migrationBuilder.DropIndex(
                name: "IX_TrackPlays_PlaylistId",
                table: "TrackPlays");

            migrationBuilder.DropColumn(
                name: "PlaylistId",
                table: "TrackPlays");
        }
    }
}
