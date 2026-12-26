using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261226034725_Scrobbles : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "Scrobble",
            table: "TrackPlays",
            type: "INTEGER",
            nullable: true);

        // An older try that no app used: a key of each user's own, and no time to send from
        migrationBuilder.Sql("DELETE FROM UserIntegrations WHERE IntegrationName = 'LastFm';");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "Scrobble",
            table: "TrackPlays");
    }
}
