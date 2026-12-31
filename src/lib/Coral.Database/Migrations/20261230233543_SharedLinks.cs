using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Coral.Database.Migrations;

/// <inheritdoc />
public partial class _20261230233543_SharedLinks : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "SharedLinks",
            columns: table => new
            {
                Id = table.Column<Guid>(type: "TEXT", nullable: false),
                Token = table.Column<string>(type: "TEXT", nullable: false),
                AlbumId = table.Column<Guid>(type: "TEXT", nullable: false),
                Downloads = table.Column<bool>(type: "INTEGER", nullable: false),
                Days = table.Column<int>(type: "INTEGER", nullable: true),
                EndsAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                DisabledAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                TrackIds = table.Column<string>(type: "TEXT", nullable: false),
                CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                UpdatedAt = table.Column<DateTime>(type: "TEXT", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_SharedLinks", x => x.Id);
            });

        migrationBuilder.CreateIndex(
            name: "IX_SharedLinks_Token",
            table: "SharedLinks",
            column: "Token",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "SharedLinks");
    }
}
