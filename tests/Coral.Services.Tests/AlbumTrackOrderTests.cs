using Coral.Services.Indexer;
using Xunit;

namespace Coral.Services.Tests;

public class AlbumTrackOrderTests
{
    private static readonly Guid Album = Guid.NewGuid();

    private static AlbumTrackOrder.TrackPosition Track(string file, int? disc, int? number) =>
        new(Guid.NewGuid(), Album, disc, number, $"/music/Album/{file}");

    private static List<string> Files(IEnumerable<AlbumTrackOrder.TrackPosition> tracks) =>
        AlbumTrackOrder.Order(tracks).Select(t => Path.GetFileName(t.FilePath)).ToList();

    [Fact]
    public void Order_ByDiscThenTrackNumber()
    {
        var order = Files([
            Track("b.flac", 2, 1),
            Track("a.flac", 1, 2),
            Track("c.flac", 1, 1),
        ]);

        Assert.Equal(["c.flac", "a.flac", "b.flac"], order);
    }

    [Fact]
    public void Order_WithoutTrackNumbers_FollowsFileOrder_Naturally()
    {
        var order = Files([
            Track("10 - Ten.flac", null, 0),
            Track("2 - Two.flac", null, 0),
            Track("1 - One.flac", null, 0),
        ]);

        Assert.Equal(["1 - One.flac", "2 - Two.flac", "10 - Ten.flac"], order);
    }

    [Fact]
    public void Order_NoDisc_CountsAsDiscOne()
    {
        var order = Files([
            Track("disc2.flac", 2, 1),
            Track("nodisc.flac", 0, 2),
            Track("disc1.flac", 1, 1),
        ]);

        Assert.Equal(["disc1.flac", "nodisc.flac", "disc2.flac"], order);
    }

    [Fact]
    public void Order_UntaggedTrack_TakesItsFilePosition()
    {
        // The second file has no number: it is track 2 by its place in the folder
        var order = Files([
            Track("01.flac", 1, 1),
            Track("02.flac", 1, 0),
            Track("03.flac", 1, 3),
        ]);

        Assert.Equal(["01.flac", "02.flac", "03.flac"], order);
    }

    [Theory]
    [InlineData("2.flac", "10.flac")]
    [InlineData("track 9", "Track 10")]
    [InlineData("a", "b")]
    [InlineData("01", "2")]
    public void NaturalComparer_SortsDigitRunsByValue(string first, string second)
    {
        Assert.True(NaturalStringComparer.Instance.Compare(first, second) < 0);
        Assert.True(NaturalStringComparer.Instance.Compare(second, first) > 0);
    }
}
