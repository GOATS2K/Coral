using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261224104429_AddMixTracklists : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "MixTracklists",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: true),
                FileSizeInBytes = table.Column<decimal>(type: "TEXT", nullable: false),
                DurationInSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                FileName = table.Column<string>(type: "TEXT", nullable: false),
                State = table.Column<int>(type: "INTEGER", nullable: false),
                Edited = table.Column<bool>(type: "INTEGER", nullable: false),
                Revision = table.Column<int>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MixTracklists", x => x.Id);
                table.ForeignKey(
                    name: "FK_MixTracklists_Tracks_TrackId",
                    column: x => x.TrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "MixTunes",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                MixTracklistId = table.Column<Guid>(type: "TEXT", nullable: false),
                Order = table.Column<int>(type: "INTEGER", nullable: false),
                StartSeconds = table.Column<int>(type: "INTEGER", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: true),
                Artist = table.Column<string>(type: "TEXT", nullable: true),
                Title = table.Column<string>(type: "TEXT", nullable: true),
                Maybe = table.Column<bool>(type: "INTEGER", nullable: false),
                Over = table.Column<bool>(type: "INTEGER", nullable: false),
                ByUser = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MixTunes", x => x.Id);
                table.ForeignKey(
                    name: "FK_MixTunes_MixTracklists_MixTracklistId",
                    column: x => x.MixTracklistId,
                    principalTable: "MixTracklists",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_MixTunes_Tracks_TrackId",
                    column: x => x.TrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.SetNull);
            });

        migrationBuilder.CreateTable(
            name: "MixTuneMatches",
            columns: table => new
            {
                MixTuneId = table.Column<Guid>(type: "TEXT", nullable: false),
                Position = table.Column<int>(type: "INTEGER", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_MixTuneMatches", x => new { x.MixTuneId, x.Position });
                table.ForeignKey(
                    name: "FK_MixTuneMatches_MixTunes_MixTuneId",
                    column: x => x.MixTuneId,
                    principalTable: "MixTunes",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "FK_MixTuneMatches_Tracks_TrackId",
                    column: x => x.TrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_MixTracklists_TrackId",
            table: "MixTracklists",
            column: "TrackId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_MixTuneMatches_TrackId",
            table: "MixTuneMatches",
            column: "TrackId");

        migrationBuilder.CreateIndex(
            name: "IX_MixTunes_MixTracklistId",
            table: "MixTunes",
            column: "MixTracklistId");

        migrationBuilder.CreateIndex(
            name: "IX_MixTunes_TrackId",
            table: "MixTunes",
            column: "TrackId");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "MixTuneMatches");

        migrationBuilder.DropTable(
            name: "MixTunes");

        migrationBuilder.DropTable(
            name: "MixTracklists");
    }
}
