using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261206022812_PerUserFavorites : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // New columns first, so existing favourites can be given to a user before the old flags go
        migrationBuilder.AddColumn<Guid>(
            name: "UserId",
            table: "FavoriteArtists",
            type: "TEXT",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<Guid>(
            name: "UserId",
            table: "FavoriteAlbums",
            type: "TEXT",
            nullable: false,
            defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

        migrationBuilder.AddColumn<string>(
            name: "ArtistFavoritedBy",
            table: "ArtistNameRules",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        migrationBuilder.AddColumn<string>(
            name: "FavoritedBy",
            table: "ArtistNameRuleEntries",
            type: "TEXT",
            nullable: false,
            defaultValue: "[]");

        // Favourites were shared: they become the first admin's (the owner's), so their favourites stay theirs.
        // Without an admin (no users yet) there's no one to give them to, and they go.
        const string admin = "(SELECT Id FROM Users WHERE Role = 1 ORDER BY CreatedAt, Id LIMIT 1)";
        migrationBuilder.Sql($"UPDATE FavoriteAlbums SET UserId = {admin} WHERE {admin} IS NOT NULL;");
        migrationBuilder.Sql($"DELETE FROM FavoriteAlbums WHERE {admin} IS NULL;");
        migrationBuilder.Sql($"UPDATE FavoriteArtists SET UserId = {admin} WHERE {admin} IS NOT NULL;");
        migrationBuilder.Sql($"DELETE FROM FavoriteArtists WHERE {admin} IS NULL;");
        // The shared Liked Songs (no owner) becomes theirs too
        migrationBuilder.Sql($"UPDATE Playlists SET UserId = {admin} WHERE Type = 1 AND UserId IS NULL;");
        migrationBuilder.Sql("DELETE FROM PlaylistTracks WHERE PlaylistId IN (SELECT Id FROM Playlists WHERE Type = 1 AND UserId IS NULL);");
        migrationBuilder.Sql("DELETE FROM Playlists WHERE Type = 1 AND UserId IS NULL;");
        // Artist merges remember whose favourite each artist was, for an exact undo
        migrationBuilder.Sql($"UPDATE ArtistNameRules SET ArtistFavoritedBy = json_array({admin}) WHERE ArtistWasFavorite = 1 AND {admin} IS NOT NULL;");
        migrationBuilder.Sql($"UPDATE ArtistNameRuleEntries SET FavoritedBy = json_array({admin}) WHERE WasFavorite = 1 AND {admin} IS NOT NULL;");

        migrationBuilder.DropIndex(
            name: "IX_FavoriteArtists_ArtistId",
            table: "FavoriteArtists");

        migrationBuilder.DropIndex(
            name: "IX_FavoriteAlbums_AlbumId",
            table: "FavoriteAlbums");

        migrationBuilder.DropColumn(
            name: "ArtistWasFavorite",
            table: "ArtistNameRules");

        migrationBuilder.DropColumn(
            name: "WasFavorite",
            table: "ArtistNameRuleEntries");

        migrationBuilder.CreateIndex(
            name: "IX_FavoriteArtists_ArtistId",
            table: "FavoriteArtists",
            column: "ArtistId");

        migrationBuilder.CreateIndex(
            name: "IX_FavoriteArtists_UserId_ArtistId",
            table: "FavoriteArtists",
            columns: new[] { "UserId", "ArtistId" },
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FavoriteAlbums_AlbumId",
            table: "FavoriteAlbums",
            column: "AlbumId");

        migrationBuilder.CreateIndex(
            name: "IX_FavoriteAlbums_UserId_AlbumId",
            table: "FavoriteAlbums",
            columns: new[] { "UserId", "AlbumId" },
            unique: true);

        migrationBuilder.AddForeignKey(
            name: "FK_FavoriteAlbums_Users_UserId",
            table: "FavoriteAlbums",
            column: "UserId",
            principalTable: "Users",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);

        migrationBuilder.AddForeignKey(
            name: "FK_FavoriteArtists_Users_UserId",
            table: "FavoriteArtists",
            column: "UserId",
            principalTable: "Users",
            principalColumn: "Id",
            onDelete: ReferentialAction.Cascade);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropForeignKey(
            name: "FK_FavoriteAlbums_Users_UserId",
            table: "FavoriteAlbums");

        migrationBuilder.DropForeignKey(
            name: "FK_FavoriteArtists_Users_UserId",
            table: "FavoriteArtists");

        migrationBuilder.DropIndex(
            name: "IX_FavoriteArtists_ArtistId",
            table: "FavoriteArtists");

        migrationBuilder.DropIndex(
            name: "IX_FavoriteArtists_UserId_ArtistId",
            table: "FavoriteArtists");

        migrationBuilder.DropIndex(
            name: "IX_FavoriteAlbums_AlbumId",
            table: "FavoriteAlbums");

        migrationBuilder.DropIndex(
            name: "IX_FavoriteAlbums_UserId_AlbumId",
            table: "FavoriteAlbums");

        migrationBuilder.DropColumn(
            name: "UserId",
            table: "FavoriteArtists");

        migrationBuilder.DropColumn(
            name: "UserId",
            table: "FavoriteAlbums");

        migrationBuilder.DropColumn(
            name: "ArtistFavoritedBy",
            table: "ArtistNameRules");

        migrationBuilder.DropColumn(
            name: "FavoritedBy",
            table: "ArtistNameRuleEntries");

        migrationBuilder.AddColumn<bool>(
            name: "ArtistWasFavorite",
            table: "ArtistNameRules",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.AddColumn<bool>(
            name: "WasFavorite",
            table: "ArtistNameRuleEntries",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateIndex(
            name: "IX_FavoriteArtists_ArtistId",
            table: "FavoriteArtists",
            column: "ArtistId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_FavoriteAlbums_AlbumId",
            table: "FavoriteAlbums",
            column: "AlbumId",
            unique: true);
    }
}
