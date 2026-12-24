using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261224194436_TagEditor : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "CoralOnly",
            table: "Artworks",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        migrationBuilder.CreateTable(
            name: "PendingRenames",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false),
                TargetPath = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_PendingRenames", x => x.Id);
                table.ForeignKey(
                    name: "FK_PendingRenames_Tracks_TrackId",
                    column: x => x.TrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TagEditorSettings",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                SaveTo = table.Column<string>(type: "TEXT", nullable: false),
                RecentRenameTemplates = table.Column<string>(type: "TEXT", nullable: false),
                RecentNameTemplates = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TagEditorSettings", x => x.Id);
                table.ForeignKey(
                    name: "FK_TagEditorSettings_Users_UserId",
                    column: x => x.UserId,
                    principalTable: "Users",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "TagOverrides",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                TrackId = table.Column<Guid>(type: "TEXT", nullable: false),
                Key = table.Column<string>(type: "TEXT", nullable: false),
                Value = table.Column<string>(type: "TEXT", nullable: true),
                FileValue = table.Column<string>(type: "TEXT", nullable: true),
                WritePending = table.Column<bool>(type: "INTEGER", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_TagOverrides", x => x.Id);
                table.ForeignKey(
                    name: "FK_TagOverrides_Tracks_TrackId",
                    column: x => x.TrackId,
                    principalTable: "Tracks",
                    principalColumn: "Id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "IX_PendingRenames_TrackId",
            table: "PendingRenames",
            column: "TrackId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TagEditorSettings_UserId",
            table: "TagEditorSettings",
            column: "UserId",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "IX_TagOverrides_TrackId_Key",
            table: "TagOverrides",
            columns: new[] { "TrackId", "Key" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "PendingRenames");

        migrationBuilder.DropTable(
            name: "TagEditorSettings");

        migrationBuilder.DropTable(
            name: "TagOverrides");

        migrationBuilder.DropColumn(
            name: "CoralOnly",
            table: "Artworks");
    }
}
