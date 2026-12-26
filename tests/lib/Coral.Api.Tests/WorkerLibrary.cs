using Coral.Database;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Api.Tests;

/// <summary>A library of its own for the analysis worker's tests: it analyses only tracks that are in the library.</summary>
internal static class WorkerLibrary
{
    public static void AddLibraryWith(this IServiceCollection services, IEnumerable<Guid> trackIds)
    {
        var name = $"Data Source=worker-{Guid.NewGuid():N};Mode=Memory;Cache=Shared;Foreign Keys=False";
        var open = new SqliteConnection(name);   // the database lives as long as this
        open.Open();
        services.AddSingleton(_ => open);
        services.AddDbContext<CoralDbContext>(o => o.UseSqlite(name));
        using var context = new CoralDbContext(new DbContextOptionsBuilder<CoralDbContext>().UseSqlite(name).Options);
        context.Database.EnsureCreated();
        foreach (var id in trackIds)
            context.Database.ExecuteSql($"INSERT INTO Tracks (Id, Title, SearchText, SortIndex, DurationInSeconds, OwnIsCompilation, AlbumId, AudioFileId) VALUES ({id}, '', '', 0, 90, 0, {id}, {id})");
    }
}
