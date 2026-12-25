using Coral.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api.Tests;

/// <summary>A database in memory with Coral's tables; it is there while its connection is open.</summary>
internal static class EmptyDatabase
{
    public static SqliteConnection Open()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        connection.Open();
        using var context = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite(connection).Options);
        context.Database.EnsureCreated();
        return connection;
    }
}
