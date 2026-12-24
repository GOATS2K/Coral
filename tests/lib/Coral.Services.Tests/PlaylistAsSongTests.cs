using System.Net;
using System.Net.Sockets;
using Coral.Services.Helpers;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>A file named like a song can be a DASH playlist that names a web address. The server must not open it.</summary>
public class PlaylistAsSongTests
{
    [SkippableFact]
    public async Task Ffprobe_OpensNoWebAddress()
    {
        Ffmpeg.SkipUnlessInstalled();
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        var song = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid()}.mp3");
        await File.WriteAllTextAsync(song, $"""
            <?xml version="1.0"?><MPD xmlns="urn:mpeg:dash:schema:mpd:2011" type="static" mediaPresentationDuration="PT9S"
            profiles="urn:mpeg:dash:profile:isoff-on-demand:2011"><Period><AdaptationSet mimeType="audio/mp4">
            <Representation id="1" bandwidth="1"><BaseURL>http://127.0.0.1:{port}/a</BaseURL><SegmentBase indexRange="0-9"/>
            </Representation></AdaptationSet></Period></MPD>
            """);
        try
        {
            // Without the list of formats ffprobe connects and waits for an answer: cancelled, so the test ends
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            try { await Ffprobe.GetAudioMetadata(song, cancellationToken: timeout.Token); }
            catch (OperationCanceledException) { }
            Assert.False(listener.Pending());
        }
        finally
        {
            File.Delete(song);
        }
    }
}
