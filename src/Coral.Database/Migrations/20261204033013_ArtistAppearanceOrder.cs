using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations
{
    /// <inheritdoc />
    public partial class ArtistAppearanceOrder : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ArtistTag",
                table: "Tracks",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AppearanceOrder",
                table: "ArtistWithRoleTrack",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "AlbumArtistTag",
                table: "Albums",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "AppearanceOrder",
                table: "AlbumArtistWithRole",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ArtistTag",
                table: "Tracks");

            migrationBuilder.DropColumn(
                name: "AppearanceOrder",
                table: "ArtistWithRoleTrack");

            migrationBuilder.DropColumn(
                name: "AlbumArtistTag",
                table: "Albums");

            migrationBuilder.DropColumn(
                name: "AppearanceOrder",
                table: "AlbumArtistWithRole");
        }
    }
}
