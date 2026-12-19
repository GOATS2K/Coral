using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.Tests;

/// <summary>
/// Play reports against a real server (POST and PUT api/history/plays): a skip before the threshold doesn't count, a play heard
/// to its threshold does. Opt-in: CORAL_LIVE_PLAYS=1 and KIRUNA_SERVICE_CORAL_URL set to a server with the PUT
/// (#369 or later). The engine is the fake one: time-pos reports stand in for audio.
/// </summary>
public class PlayReportLiveTests
{
    [Fact]
    public async Task ASkipDoesNotCountAndAPlayToTheThresholdDoes()
    {
        if (Environment.GetEnvironmentVariable("CORAL_LIVE_PLAYS") != "1" || RealServer.Url is null) return;
        var api = await RealServer.SignIn();
        var before = (await api.MostPlayedAlbums(100)).Select(a => a.Id).ToHashSet();
        var albums = new List<AlbumDto>();
        foreach (var summary in (await api.Albums(limit: 50, offset: 0)).Data.Where(a => !before.Contains(a.Id)))
        {
            var album = await api.Album(summary.Id);
            if (album.Tracks.Count > 0) albums.Add(album);
            if (albums.Count == 2) break;
        }
        Assert.True(albums.Count == 2, "needs two albums that were never played");
        var skipped = albums[0].Tracks[0];
        var heard = albums[1].Tracks[0];

        var engine = new FakeEngine();
        var player = new Player(engine, () => api) { Autoplay = false };
        player.Play([skipped, heard], _ => null);
        player.Handle(new EngineEvent.FileLoaded());
        // A skip after 3 s, or just short of the threshold for a shorter track (tests/Content has 2 s tracks).
        Hear(player, 0, Math.Min(3, PlayReporter.Threshold(skipped.DurationInSeconds) - 0.25));
        player.Next();
        player.Handle(new EngineEvent.FileLoaded());
        Hear(player, 0, PlayReporter.Threshold(heard.DurationInSeconds));
        await player.EndPlay();

        var after = (await api.MostPlayedAlbums(100)).Select(a => a.Id).ToList();
        Assert.Contains(albums[1].Id, after);
        Assert.DoesNotContain(albums[0].Id, after);
    }

    private static void Hear(Player player, double from, double to)
    {
        for (var at = from; at <= to + 1e-9; at += 0.25) player.Handle(new EngineEvent.TimePos(at));
    }
}
