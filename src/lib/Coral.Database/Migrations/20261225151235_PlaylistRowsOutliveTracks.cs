using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261225151235_PlaylistRowsOutliveTracks : Migration
{
    // Plain SQL: on SQLite, EF builds the table again and puts the foreign key back that the model leaves out
    // (ExcludeForeignKeyFromMigrations). A later migration that makes EF build this table again does so too:
    // PlaylistRowsMigrationTests fails then. Nothing refers to PlaylistTracks, so all of it is one transaction.
    private static string Rebuild(string foreignKey) => $"""
        CREATE TABLE "new_PlaylistTracks" (
            "Id" TEXT NOT NULL CONSTRAINT "PK_PlaylistTracks" PRIMARY KEY,
            "CreatedAt" TEXT NOT NULL DEFAULT (CURRENT_TIMESTAMP),
            "PlaylistId" TEXT NOT NULL,
            "Position" INTEGER NOT NULL,
            "TrackId" TEXT NOT NULL,
            "UpdatedAt" TEXT NOT NULL DEFAULT (CURRENT_TIMESTAMP),
            CONSTRAINT "FK_PlaylistTracks_Playlists_PlaylistId" FOREIGN KEY ("PlaylistId") REFERENCES "Playlists" ("Id") ON DELETE CASCADE{foreignKey}
        );
        INSERT INTO "new_PlaylistTracks" ("Id", "CreatedAt", "PlaylistId", "Position", "TrackId", "UpdatedAt")
        SELECT "Id", "CreatedAt", "PlaylistId", "Position", "TrackId", "UpdatedAt" FROM "PlaylistTracks";
        DROP TABLE "PlaylistTracks";
        ALTER TABLE "new_PlaylistTracks" RENAME TO "PlaylistTracks";
        CREATE INDEX "IX_PlaylistTracks_PlaylistId_TrackId" ON "PlaylistTracks" ("PlaylistId", "TrackId");
        CREATE INDEX "IX_PlaylistTracks_TrackId" ON "PlaylistTracks" ("TrackId");
        """;

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder) => migrationBuilder.Sql(Rebuild(""));

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("""DELETE FROM "PlaylistTracks" WHERE "TrackId" NOT IN (SELECT "Id" FROM "Tracks");""");
        migrationBuilder.Sql(Rebuild(
            """, CONSTRAINT "FK_PlaylistTracks_Tracks_TrackId" FOREIGN KEY ("TrackId") REFERENCES "Tracks" ("Id") ON DELETE CASCADE"""));
    }
}
