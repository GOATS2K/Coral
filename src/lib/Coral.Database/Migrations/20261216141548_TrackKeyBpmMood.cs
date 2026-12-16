using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261216141548_TrackKeyBpmMood : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<double>(
            name: "Bpm",
            table: "Tracks",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<float>(
            name: "MoodAggressive",
            table: "Tracks",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<float>(
            name: "MoodHappy",
            table: "Tracks",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<float>(
            name: "MoodRelaxed",
            table: "Tracks",
            type: "REAL",
            nullable: true);

        migrationBuilder.AddColumn<string>(
            name: "MusicalKey",
            table: "Tracks",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "MusicalKeySource",
            table: "Tracks",
            type: "INTEGER",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Bpm",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "MoodAggressive",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "MoodHappy",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "MoodRelaxed",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "MusicalKey",
            table: "Tracks");

        migrationBuilder.DropColumn(
            name: "MusicalKeySource",
            table: "Tracks");
    }
}
