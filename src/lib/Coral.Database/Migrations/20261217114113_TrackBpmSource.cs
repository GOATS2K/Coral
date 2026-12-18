using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261217114113_TrackBpmSource : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "BpmSource",
            table: "Tracks",
            type: "INTEGER",
            nullable: true);

        // Every BPM so far came from a tag (BpmSource.Tag = 0).
        migrationBuilder.Sql("UPDATE Tracks SET BpmSource = 0 WHERE Bpm IS NOT NULL");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "BpmSource",
            table: "Tracks");
    }
}
