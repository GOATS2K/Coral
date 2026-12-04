using System.Net;
using Coral.Configuration;
using Coral.Database;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api;

/// <summary>
/// A Coral server running inside the desktop app. Send API requests through <see cref="Handler"/> (with
/// <see cref="BaseAddress"/>): they go through the same pipeline as network requests (authentication, controllers,
/// validation) without a socket. Dispose when the app closes: that stops the workers and closes the databases.
/// </summary>
public sealed record EmbeddedCoral(HttpMessageHandler Handler, Uri BaseAddress, WebApplication App) : IAsyncDisposable
{
    /// <summary>
    /// The path of a track's audio file, for a player that opens files itself (mpv), or null if the track is
    /// unknown. In-process only: never exposed over the network.
    /// </summary>
    public async Task<string?> GetLocalFile(Guid trackId, CancellationToken cancellationToken = default)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        return await context.Tracks
            .Where(t => t.Id == trackId)
            .Select(t => t.AudioFile.FilePath)
            .FirstOrDefaultAsync(cancellationToken);
    }

    public async ValueTask DisposeAsync()
    {
        await App.StopAsync();
        await App.DisposeAsync();
        // Pooled connections keep the SQLite files open after the host is gone
        SqliteConnection.ClearAllPools();
    }
}

public static class CoralHost
{
    /// <summary>
    /// Starts a Coral server inside this process, with no network listener. Applies migrations first.
    /// </summary>
    /// <param name="dataDirectory">
    /// Where the databases and caches live; null for the default (the same folder a standalone server uses).
    /// Must be called before anything else reads Coral's configuration, which is process-wide.
    /// </param>
    public static async Task<EmbeddedCoral> StartEmbedded(string? dataDirectory, CancellationToken cancellationToken = default)
    {
        if (dataDirectory != null)
        {
            Environment.SetEnvironmentVariable("CORAL_Paths__Data", dataDirectory);
            if (Path.GetFullPath(ApplicationConfiguration.AppData) != Path.GetFullPath(dataDirectory))
                throw new InvalidOperationException(
                    $"Coral's configuration was read before StartEmbedded; its data folder is {ApplicationConfiguration.AppData}");
        }

        var app = CoralServer.Build(new CoralServerOptions { Embedded = true });
        await CoralServer.InitializeDatabases(app);
        await app.StartAsync(cancellationToken);

        var server = app.GetTestServer();
        // In-process requests come from this machine: mark them so, for anything that allows only local callers
        var handler = server.CreateHandler(context => context.Connection.RemoteIpAddress = IPAddress.Loopback);
        return new EmbeddedCoral(handler, server.BaseAddress, app);
    }
}
