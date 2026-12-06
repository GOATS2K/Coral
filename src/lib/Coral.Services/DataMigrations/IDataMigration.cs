namespace Coral.Services.DataMigrations;

/// <summary>
/// One-time work on the database's content (not its schema: EF migrations do that), run once per install by the
/// DataMigrationWorker and recorded in the DataMigrations table. A logic change later ships as a new migration with a
/// new Id; an applied one never runs again.
/// <para>
/// Every migration must be idempotent and safe to interrupt: a crash or shutdown mid-run means it runs again, from the
/// start, on the next start. A migration that can't finish throws: it isn't recorded, later ones wait, and it's tried
/// again on the next start. Throw <see cref="DataMigrationException"/> with a short, fixed reason (no paths or
/// exception text) to have it shown in /api/health; anything else shows as its exception type. Work that can't be done
/// for some rows (an unreachable file) is skipped with a warning, not a failure, or one such row would hold back every
/// later migration forever.
/// </para>
/// </summary>
public interface IDataMigration
{
    /// <summary>"yyyy_MM_dd_NN_Name": migrations run in the ordinal order of their Ids.</summary>
    string Id { get; }

    /// <summary>One line for the log and system info.</summary>
    string Description { get; }

    Task Run(IServiceProvider services, CancellationToken cancellationToken);
}

/// <summary>A migration that can't run yet; its message is a fixed, friendly line, shown in /api/health.</summary>
public class DataMigrationException(string message) : Exception(message);
