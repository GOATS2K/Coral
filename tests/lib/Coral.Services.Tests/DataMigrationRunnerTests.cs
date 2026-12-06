using Coral.Services.DataMigrations;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

public class DataMigrationRunnerTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private class Fake(string id, List<string> ran, Exception? fails = null) : IDataMigration
    {
        public string Id => id;
        public string Description => $"fake {id}";

        public Task Run(IServiceProvider services, CancellationToken cancellationToken)
        {
            ran.Add(id);
            return fails == null ? Task.CompletedTask : Task.FromException(fails);
        }
    }

    private (DataMigrationRunner Runner, DataMigrationStatus Status) Runner(params IDataMigration[] migrations)
    {
        var status = new DataMigrationStatus();
        return (new DataMigrationRunner(TestDatabase.Context, status, Substitute.For<ILogger<DataMigrationRunner>>(), migrations),
            status);
    }

    private Task<List<string>> Recorded() =>
        TestDatabase.Context.DataMigrations.OrderBy(m => m.Id).Select(m => m.Id).ToListAsync();

    [Fact]
    public async Task RunPending_RunsInIdOrder_RecordsEach_AndNeverRunsOneTwice()
    {
        var ran = new List<string>();
        var (runner, status) = Runner(new Fake("2026_12_07_01_B", ran), new Fake("2026_12_06_01_A", ran));

        await runner.RunPending(null!, CancellationToken.None);
        await runner.RunPending(null!, CancellationToken.None);

        Assert.Equal(["2026_12_06_01_A", "2026_12_07_01_B"], ran);
        Assert.Equal(["2026_12_06_01_A", "2026_12_07_01_B"], await Recorded());
        Assert.Null(status.Failure);
        var row = await TestDatabase.Context.DataMigrations.FirstAsync();
        Assert.Equal(DataMigrationRunner.AppVersion, row.AppVersion);
    }

    [Fact]
    public async Task RunPending_AFailure_IsNotRecorded_StopsLaterOnes_AndRunsAgainNextTime()
    {
        var ran = new List<string>();
        var failing = new Fake("2026_12_06_01_A", ran, new DataMigrationException("Cover art is off"));
        var later = new Fake("2026_12_06_02_B", ran);
        var (runner, status) = Runner(failing, later);

        await runner.RunPending(null!, CancellationToken.None);

        Assert.Equal(["2026_12_06_01_A"], ran);
        Assert.Empty(await Recorded());
        Assert.Equal(new DataMigrationFailure("2026_12_06_01_A", "Cover art is off"), status.Failure);

        // Next start, once it can run
        var (fixedRunner, _) = Runner(new Fake("2026_12_06_01_A", ran), later);
        await fixedRunner.RunPending(null!, CancellationToken.None);
        Assert.Equal(["2026_12_06_01_A", "2026_12_06_02_B"], await Recorded());
    }

    [Fact]
    public async Task RunPending_AnUnexpectedException_ShowsOnlyItsType()
    {
        var (runner, status) = Runner(new Fake("2026_12_06_01_A", [], new IOException("/secret/path is gone")));

        await runner.RunPending(null!, CancellationToken.None);

        Assert.Equal("IOException; see the log", status.Failure!.Reason);
    }

    [Fact]
    public async Task RunPending_FreshDatabase_RecordsEveryMigrationWithoutRunningIt()
    {
        await TestDatabase.Context.Tracks.ExecuteDeleteAsync();
        var ran = new List<string>();
        var (runner, _) = Runner(new Fake("2026_12_06_01_A", ran), new Fake("2026_12_06_02_B", ran));

        await runner.RunPending(null!, CancellationToken.None);

        Assert.Empty(ran);
        Assert.Equal(["2026_12_06_01_A", "2026_12_06_02_B"], await Recorded());
    }

    [Fact]
    public void Discover_FindsTheMigrations_WithWellFormedUniqueIds()
    {
        var ids = DataMigrationRunner.Discover().Select(m => m.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        Assert.All(ids, id => Assert.Matches(@"^\d{4}_\d{2}_\d{2}_\d{2}_[A-Za-z]+$", id));
    }
}
