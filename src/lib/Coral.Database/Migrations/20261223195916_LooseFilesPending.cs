using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261223195916_LooseFilesPending : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<bool>(
            name: "LooseFilesPending",
            table: "MusicLibraries",
            type: "INTEGER",
            nullable: false,
            defaultValue: false);

        // Every library scanned so far: its next scan reads its loose files again (IndexerService)
        migrationBuilder.Sql("UPDATE MusicLibraries SET LooseFilesPending = 1;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "LooseFilesPending",
            table: "MusicLibraries");
    }
}
