using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

public class FileDatesTests
{
    private static readonly DateTime Now = new(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Y2010 = new(2010, 1, 10, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Y2020 = new(2020, 3, 3, 0, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void TheOlderOfCreatedAndModifiedWins()
    {
        Assert.Equal(Y2010, FileDates.Added(Y2020, Y2010, Now));
        Assert.Equal(Y2010, FileDates.Added(Y2010, Y2020, Now));
    }

    [Fact]
    public void DatesBefore1995AreIgnored()
    {
        Assert.Equal(Y2020, FileDates.Added(new DateTime(1980, 1, 1, 0, 0, 0, DateTimeKind.Utc), Y2020, Now));
        Assert.Equal(new DateTime(1995, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            FileDates.Added(new DateTime(1995, 1, 1, 0, 0, 0, DateTimeKind.Utc), Y2020, Now));
    }

    [Fact]
    public void FutureDatesAreIgnored()
    {
        Assert.Equal(Y2020, FileDates.Added(Now.AddDays(30), Y2020, Now));
        Assert.Equal(Now.AddHours(1), FileDates.Added(Now.AddHours(1), Now.AddDays(30), Now));
    }

    [Fact]
    public void NoUsableDateIsNull()
    {
        Assert.Null(FileDates.Added(DateTime.FromFileTimeUtc(0), Now.AddYears(1), Now));
    }
}
