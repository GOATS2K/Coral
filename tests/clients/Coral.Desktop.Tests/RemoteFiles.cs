using System.Net;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The files of a pretend server on another computer: file-info, the stream link and the bytes behind it.</summary>
internal sealed class RemoteFiles(ICoralApi api) : HttpMessageHandler
{
    public sealed record ServerFile(string Name, byte[] Bytes, DateTimeOffset? At);

    public static readonly DateTimeOffset At = new(2024, 5, 1, 10, 0, 0, TimeSpan.Zero);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, ServerFile> _files = [];

    /// <summary>The tracks whose bytes were asked for, in order.</summary>
    public System.Collections.Concurrent.ConcurrentQueue<Guid> Fetched { get; } = [];
    public HttpStatusCode Status { get; set; } = HttpStatusCode.OK;
    public bool Away { get; set; }
    /// <summary>The connection ends after the first half.</summary>
    public bool Cut { get; set; }
    /// <summary>Not done: the second half waits for it.</summary>
    public TaskCompletionSource Hold { get; set; } = Released();
    /// <summary>What happens on the server just before the bytes go out.</summary>
    public Action? BeforeBytes { get; set; }

    public static TaskCompletionSource Released()
    {
        var done = new TaskCompletionSource();
        done.SetResult();
        return done;
    }

    public void Put(SimpleTrackDto track, string name, string bytes, DateTimeOffset? at)
    {
        _files[track.Id] = new(name, System.Text.Encoding.UTF8.GetBytes(bytes), at);
        api.TrackFileInfo(track.Id, Arg.Any<CancellationToken>()).Returns(_ =>
        {
            if (Away) throw CoralApiException.UnreachableServer(new HttpRequestException("away"));
            var f = Of(track.Id);
            return Task.FromResult(new TrackFileInfoDto { FileName = f.Name, SizeInBytes = f.Bytes.Length, ModifiedAt = f.At });
        });
    }

    public void Put(SimpleTrackDto track, string name, string bytes) => Put(track, name, bytes, At);

    private ServerFile Of(Guid id) => _files[id];

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        if (Away) throw new HttpRequestException("away");
        var id = Guid.Parse(request.RequestUri!.Segments[^1]);
        Fetched.Enqueue(id);
        BeforeBytes?.Invoke();
        var bytes = Status == HttpStatusCode.OK ? Of(id).Bytes : [];
        return Task.FromResult(new HttpResponseMessage(Status) { Content = new StreamContent(new Body(this, bytes)) });
    }

    private sealed class Body(RemoteFiles server, byte[] bytes) : MemoryStream(bytes)
    {
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
        {
            var half = Length / 2;
            if (Position < half) return await base.ReadAsync(buffer[..(int)Math.Min(buffer.Length, half - Position)], ct);
            if (server.Cut) throw new HttpIOException(HttpRequestError.ResponseEnded);
            await server.Hold.Task.WaitAsync(ct);
            return await base.ReadAsync(buffer, ct);
        }
    }
}

/// <summary>A disk that gets full.</summary>
internal sealed class FullDisk(string directory) : DownloadFiles(directory)
{
    public bool Full { get; set; }
    private static IOException NoSpace() => new("No space left on device", 28);
    public override Stream Create(string part) { var file = base.Create(part); if (!Full) return file; file.Dispose(); throw NoSpace(); }
    public override Task Copy(string from, string part, CancellationToken stop) { if (!Full) return base.Copy(from, part, stop); File.WriteAllBytes(part, [1]); throw NoSpace(); }
}
