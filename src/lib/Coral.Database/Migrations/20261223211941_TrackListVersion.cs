using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <summary>The Tracks list's version (<see cref="Coral.Database.TrackListVersion"/>).</summary>
public partial class _20261223211941_TrackListVersion : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        foreach (var sql in Coral.Database.TrackListVersion.Create()) migrationBuilder.Sql(sql);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        foreach (var sql in Coral.Database.TrackListVersion.Drop()) migrationBuilder.Sql(sql);
    }
}
