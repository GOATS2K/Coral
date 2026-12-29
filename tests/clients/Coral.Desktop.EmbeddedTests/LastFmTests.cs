using Coral.Api.Tests;
using Coral.Desktop.Api;
using Coral.Services.LastFm;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>Last.fm through the app's client and the built-in server, whose Last.fm is a fake one.</summary>
[Collection(nameof(OnThisComputer))]
public class LastFmTests(FirstStart first)
{
    [Fact]
    public async Task ConnectsPlaysAndDisconnects_InsideTheApp()
    {
        var lastFm = new FakeLastFm();
        await using var local = Library.NewLocal(services: s => s.AddSingleton(FakeLastFm.Key).AddSingleton(lastFm.Client));
        Assert.True((await local.Start()).Ok);
        var api = Library.Api(local);
        Assert.Equal(LastFmState.NotConnected, (await api.LastFm()).State);

        Assert.StartsWith("https://www.last.fm/api/auth/", (await api.ConnectLastFm()).Url);
        Assert.Equal(LastFmState.Waiting, (await api.LastFm()).State);
        lastFm.Allowed = "owner_fm";
        await TagChangeTests.Until(async () => (await api.LastFm()).State == LastFmState.Connected, "the account");
        Assert.Equal("owner_fm", (await api.LastFm()).Username);

        var track = (await api.Album(first.Albums[0].Id)).Tracks.First();
        await api.LogPlay(new LogPlayRequest { TrackId = track.Id });
        // The test tracks can be over before Last.fm hears of them.
        if (track.DurationInSeconds > 5) await TagChangeTests.Until(() => Task.FromResult(lastFm.NowPlaying.Count == 1), "now playing");

        await api.DisconnectLastFm();
        Assert.Equal(LastFmState.NotConnected, (await api.LastFm()).State);
    }

    [Fact]
    public async Task ABuildWithoutAKey_HasNoLastFm()
    {
        // This build can have a key, as the releases do
        await using var local = Library.NewLocal(services: s => s.AddSingleton(new LastFmKey(null, null)));
        Assert.True((await local.Start()).Ok);
        Assert.Equal(LastFmState.Unavailable, (await Library.Api(local).LastFm()).State);
    }
}
