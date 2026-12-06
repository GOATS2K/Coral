using System.Net;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;

namespace Coral.Desktop.Tests;

/// <summary>Linux QA (4fc3cad): an album without artwork was asked for on every track change; MPRIS logged libX11.</summary>
public class ArtworkMissingTests
{
    private sealed class Counting(HttpStatusCode status) : HttpMessageHandler
    {
        public int Requests;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Interlocked.Increment(ref Requests);
            return Task.FromResult(new HttpResponseMessage(status) { Content = new ByteArrayContent([1, 2, 3]) });
        }
    }

    [Fact]
    public async Task AMissingCoverIsAskedForOnceASession()
    {
        var handler = new Counting(HttpStatusCode.NotFound);
        var store = new ImageStore(handler);
        var url = new Uri("http://127.0.0.1:1/api/Artwork?albumId=a&size=Medium");
        for (var i = 0; i < 5; i++)
        {
            var e = await Assert.ThrowsAsync<HttpRequestException>(() => store.Bytes(url));
            Assert.Equal(HttpStatusCode.NotFound, e.StatusCode);
        }
        Assert.Equal(1, handler.Requests);
    }

    [Fact]
    public async Task OtherFailuresAreTriedAgain()
    {
        var handler = new Counting(HttpStatusCode.InternalServerError);
        var store = new ImageStore(handler);
        var url = new Uri("http://127.0.0.1:1/api/Artwork?albumId=b&size=Medium");
        for (var i = 0; i < 3; i++) await Assert.ThrowsAsync<HttpRequestException>(() => store.Bytes(url));
        Assert.Equal(3, handler.Requests);
    }

    // LinuxMediaSession runs only on Linux (MediaSessions.cs).
    [LinuxTheory]
    [InlineData("unix:path=/run/user/1000/bus", null, false, "unix:path=/run/user/1000/bus")]
    [InlineData(null, "/run/user/1000", true, "unix:path=/run/user/1000/bus")]
    [InlineData(null, "/run/user/1000", false, null)]
    [InlineData(null, null, false, null)]
    public void TheSessionBusIsFoundWithoutX11(string? address, string? runtime, bool socket, string? expected) =>
        Assert.Equal(expected, LinuxMediaSession.SessionBus(
            name => name == "DBUS_SESSION_BUS_ADDRESS" ? address : name == "XDG_RUNTIME_DIR" ? runtime : null, _ => socket));
}
