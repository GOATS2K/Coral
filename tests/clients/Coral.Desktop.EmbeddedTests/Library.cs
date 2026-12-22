using Coral.Api;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>The embedding worker downloads its model when it starts: these tests wait instead, so CI downloads nothing.</summary>
public sealed class NoModelDownload : IEmbeddingModelDownloader
{
    public static void Use(IServiceCollection services) => services.AddSingleton<IEmbeddingModelDownloader, NoModelDownload>();

    public Task EnsureModelExists(CancellationToken cancellationToken = default) => Task.Delay(Timeout.Infinite, cancellationToken);
}

internal static class Library
{
    /// <summary>The app's ThisComputer, with the built-in server on <see cref="TestFolders.Data"/> and no model download.</summary>
    public static ThisComputer NewLocal(Action<LocalConnection, string?>? sent = null, Action<IServiceCollection>? services = null) =>
        new(new ThisComputerOptions
        {
            StartEmbedded = ct => CoralHost.StartEmbedded(new EmbeddedCoralOptions
            {
                ConfigureServices = s =>
                {
                    NoModelDownload.Use(s);
                    services?.Invoke(s);
                },
            }, ct),
            Sent = sent,
        });

    /// <summary>
    /// Desktop's own API client on the library on this computer, as the shell makes it: no token of its own, the
    /// handler sets the connection's.
    /// </summary>
    public static CoralApi Api(ThisComputer local) =>
        new(ThisComputer.Base, new Tokens("set-by-the-handler", null), _ => { }, () => { }, handler: local.Handler);

    /// <summary>Waits until the scan of the music folder has indexed its tracks and the album count stays the same.</summary>
    public static async Task<IReadOnlyList<SimpleAlbumDto>> WaitForAlbums(ICoralApi api)
    {
        var deadline = DateTime.UtcNow.AddMinutes(2);
        var last = -1;
        while (true)
        {
            var albums = await api.AllAlbums();
            var folders = await api.MusicFolders();
            var indexed = folders.Count > 0 && folders.All(f => f.Scan is null || f.Scan.TracksAdded + f.Scan.TracksUpdated + f.Scan.TracksSkipped >= f.Scan.ExpectedTracks);
            if (indexed && albums.Count > 0 && albums.Count == last) return albums;
            last = albums.Count;
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"The scan didn't finish in 2 minutes ({albums.Count} albums)");
            await Task.Delay(500);
        }
    }
}
