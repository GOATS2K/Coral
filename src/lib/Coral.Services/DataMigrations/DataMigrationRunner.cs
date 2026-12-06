using System.Diagnostics;
using Coral.Database;
using Coral.Database.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Coral.Services.DataMigrations;

/// <summary>A migration that failed: the reason is a fixed line, safe for the anonymous /api/health.</summary>
public record DataMigrationFailure(string Id, string Reason);

/// <summary>
/// Where the startup data migrations are (a singleton): scans wait for <see cref="Completed"/>, and /api/health reports
/// <see cref="Failure"/>.
/// </summary>
public class DataMigrationStatus
{
    private readonly TaskCompletionSource _completed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Done for this run, whether every migration applied or one failed.</summary>
    public Task Completed => _completed.Task;

    public DataMigrationFailure? Failure { get; private set; }

    public void Fail(DataMigrationFailure failure) => Failure = failure;

    public void Complete() => _completed.TrySetResult();
}

/// <summary>Runs the data migrations this install hasn't had, in Id order, and records each one applied.</summary>
public class DataMigrationRunner
{
    private readonly CoralDbContext _context;
    private readonly DataMigrationStatus _status;
    private readonly ILogger<DataMigrationRunner> _logger;
    private readonly IReadOnlyList<IDataMigration> _migrations;

    public DataMigrationRunner(CoralDbContext context, DataMigrationStatus status, ILogger<DataMigrationRunner> logger,
        IEnumerable<IDataMigration>? migrations = null)
    {
        _context = context;
        _status = status;
        _logger = logger;
        _migrations = (migrations ?? Discover()).OrderBy(m => m.Id, StringComparer.Ordinal).ToList();
    }

    /// <summary>Every IDataMigration in this assembly, as ConfigMigration finds config migrators.</summary>
    public static IEnumerable<IDataMigration> Discover() =>
        typeof(IDataMigration).Assembly.GetTypes()
            .Where(t => typeof(IDataMigration).IsAssignableFrom(t) && t is { IsInterface: false, IsAbstract: false })
            .Select(t => (IDataMigration)Activator.CreateInstance(t)!);

    public static string AppVersion => typeof(DataMigrationRunner).Assembly.GetName().Version?.ToString() ?? "unknown";

    /// <summary>
    /// Runs the pending migrations; stops at the first that fails (later ones may depend on it), which is tried again on
    /// the next start. A fresh database (no tracks, nothing recorded) has nothing to migrate: every migration is
    /// recorded without running.
    /// </summary>
    public async Task RunPending(IServiceProvider services, CancellationToken cancellationToken)
    {
        var applied = (await _context.DataMigrations.Select(m => m.Id).ToListAsync(cancellationToken)).ToHashSet();
        var pending = _migrations.Where(m => !applied.Contains(m.Id)).ToList();
        if (pending.Count == 0)
            return;

        if (applied.Count == 0 && !await _context.Tracks.AnyAsync(cancellationToken))
        {
            foreach (var migration in pending)
                Record(migration, 0);
            await _context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("New database: {Count} data migrations recorded without running", pending.Count);
            return;
        }

        foreach (var migration in pending)
        {
            _logger.LogInformation("Data migration {Id}: {Description}", migration.Id, migration.Description);
            var started = Stopwatch.StartNew();
            try
            {
                await migration.Run(services, cancellationToken);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                var reason = ex is DataMigrationException ? ex.Message : $"{ex.GetType().Name}; see the log";
                _status.Fail(new DataMigrationFailure(migration.Id, reason));
                _logger.LogError(ex, "Data migration {Id} failed; it runs again on the next start, and later ones wait for it",
                    migration.Id);
                return;
            }
            Record(migration, started.ElapsedMilliseconds);
            await _context.SaveChangesAsync(cancellationToken);
            _logger.LogInformation("Data migration {Id} done in {Seconds:0.0} s", migration.Id, started.Elapsed.TotalSeconds);
        }
    }

    private void Record(IDataMigration migration, long durationMs) =>
        _context.DataMigrations.Add(new DataMigration
        {
            Id = migration.Id,
            AppliedAt = DateTime.UtcNow,
            DurationMs = durationMs,
            AppVersion = AppVersion,
        });
}
