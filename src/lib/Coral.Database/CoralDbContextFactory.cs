using Coral.Configuration;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Coral.Database;

public class CoralDbContextFactory : IDesignTimeDbContextFactory<CoralDbContext>
{
    public CoralDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<CoralDbContext>();
        optionsBuilder.UseSqlite($"Data Source={DatabasePath(ApplicationConfiguration.HasConfigurationLocation)}");
        return new CoralDbContext(optionsBuilder.Options);
    }

    /// <summary>
    /// The configured coral.db (CORAL_Paths__Data when set). In a container with neither /config nor
    /// CORAL_Paths__Data (an agent box), a scratch file instead: `dotnet ef migrations add/remove` never open it.
    /// </summary>
    public static string DatabasePath(bool hasConfigurationLocation)
    {
        if (hasConfigurationLocation)
            return ApplicationConfiguration.SqliteDbPath;

        var scratch = Path.Combine(Path.GetTempPath(), "coral-design-time");
        Directory.CreateDirectory(scratch);
        return Path.Combine(scratch, "coral.db");
    }
}
