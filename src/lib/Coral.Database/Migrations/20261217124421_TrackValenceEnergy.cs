using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261217124421_TrackValenceEnergy : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<float>(
            name: "Energy",
            table: "Tracks",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<float>(
            name: "Valence",
            table: "Tracks",
            type: "REAL",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Energy",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "Valence",
            table: "Tracks");
    }
}
