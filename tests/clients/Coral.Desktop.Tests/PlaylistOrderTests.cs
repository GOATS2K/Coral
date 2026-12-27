using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Tests;

/// <summary>
/// The queue's order after its playlist is reordered (#560), on plain lists. Digits are the playlist's tracks, letters
/// are other entries (Play next, Add to queue), and * marks the playing one.
/// </summary>
public class PlaylistOrderTests
{
    private static readonly Guid Playlist = Guid.NewGuid();
    private readonly Dictionary<char, PlaylistTrackDto> _entries = "123456".ToDictionary(c => c, c => Entry(Make.Track(c.ToString())));

    private static PlaylistTrackDto Entry(SimpleTrackDto track) => new() { Id = Guid.NewGuid(), Position = 0, AddedAt = DateTimeOffset.UnixEpoch, Track = track };

    [Theory]
    // A playlist track plays
    [InlineData("1*2345", "15234", "1*5234")]
    [InlineData("123*45", "12453", "12453*")] // the playing row to the last place
    [InlineData("123*45", "31245", "3*1245")] // and to the first
    [InlineData("123*45", "23451", "23*451")] // a played one below it plays again
    [InlineData("123*45", "51234", "5123*4")] // one to come above it is passed
    // Play next stays next, Add to queue stays last
    [InlineData("1*A2345", "15234", "1*A5234")]
    [InlineData("1*AB2345", "23145", "231*AB45")]
    [InlineData("1*AB2345", "23451", "23451*AB")]
    [InlineData("12*345AB", "13452", "13452*AB")]
    [InlineData("12*345AB", "21345", "2*1345AB")]
    [InlineData("12*A345B", "23451", "2*A3451B")]
    [InlineData("12345*A", "51234", "5*A1234")] // next and last at once: next
    // In between, and already played
    [InlineData("1*23X45", "12453", "1*24X53")]
    [InlineData("1*23X45", "23451", "23451*X")]
    [InlineData("1X2*345", "21345", "X2*1345")]
    // Another entry plays: played and coming tracks are ordered on their own
    [InlineData("1A*2345", "15234", "1A*5234")]
    [InlineData("1A*2345", "23451", "1A*2345")]
    [InlineData("12A*B345", "21543", "21A*B543")]
    // Up next in the user's own order takes the playlist's
    [InlineData("1*5324", "14235", "1*4235")]
    // Nothing plays
    [InlineData("12345", "54321", "54321")]
    // A track that left the playlist, and one that isn't in the queue
    [InlineData("1*2345", "1543", "1*2543")]
    [InlineData("1*234", "146532", "1*432")]
    public void TheQueueTakesThePlaylistsOrder(string queue, string playlist, string expected)
    {
        var playing = queue.IndexOf('*') - 1;
        var items = queue.Replace("*", "").Select(c => char.IsDigit(c) ? QueueItem.Of(_entries[c], Playlist) : new QueueItem(Make.Track(c.ToString()), null)).ToList();
        Guid? current = playing >= 0 ? items[playing].Id : null;

        var arranged = PlaylistOrder.Arrange(items, current, Playlist, playlist.Select(c => _entries[c]).ToList());

        Assert.Equal(expected, string.Concat(arranged.Select(q => q.Track.Title + (q.Id == current ? "*" : ""))));
    }

    [Fact]
    public void ACopyWithoutItsEntryTakesTheFirstFreeOne()
    {
        var twice = Make.Track("Twice");
        PlaylistTrackDto a = Entry(twice), b = Entry(Make.Track("Other")), c = Entry(twice), d = Entry(twice);
        QueueItem Bare(PlaylistTrackDto e) => new(e.Track, null, Playlist: Playlist);

        Assert.Equal([a.Id, b.Id, c.Id], PlaylistOrder.Match([Bare(a), Bare(b), Bare(c)], Playlist, [a, b, c]).Select(q => q.PlaylistEntry!.Value));
        // One that knows its entry keeps it
        Assert.Equal([c.Id, a.Id, d.Id], PlaylistOrder.Match([QueueItem.Of(c, Playlist), Bare(a), Bare(c)], Playlist, [a, b, c, d]).Select(q => q.PlaylistEntry!.Value));
        // Too many copies, a track that left, another playlist's track, and the user's own: none
        Assert.All(PlaylistOrder.Match([Bare(a), Bare(b), Bare(a) with { Playlist = Guid.NewGuid() }, Bare(a) with { Playlist = null }], Playlist, []),
            q => Assert.Null(q.PlaylistEntry));
    }
}
