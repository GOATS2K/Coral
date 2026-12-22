using System.Net;
using System.Net.Http.Json;
using Coral.Configuration;
using Coral.Database;
using Coral.Dto.Auth;
using Coral.Dto.Mapping;
using Coral.Services;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Coral.Api;

/// <summary>
/// A Coral server running inside the desktop app. Send API requests through <see cref="Handler"/> (with
/// <see cref="BaseAddress"/>): they go through the same pipeline as network requests (authentication, controllers,
/// validation) without a socket. Dispose when the app closes: that stops the workers, closes the databases and
/// gives up the data folder.
/// </summary>
public sealed class EmbeddedCoral : IAsyncDisposable
{
    private readonly DataFolderLock _folderLock;
    private readonly TestServer _server;

    internal EmbeddedCoral(WebApplication app, TestServer server, HttpMessageHandler handler, DataFolderLock folderLock)
    {
        App = app;
        _server = server;
        Handler = handler;
        _folderLock = folderLock;
    }

    public HttpMessageHandler Handler { get; }

    public Uri BaseAddress => _server.BaseAddress;

    public WebApplication App { get; }

    /// <summary>The data folder this server has open.</summary>
    public string DataFolder => _folderLock.Folder;

    /// <summary>
    /// A WebSocket client that connects in-process, for SignalR's WebSocketFactory. Its requests are marked as from
    /// loopback, like <see cref="Handler"/>'s.
    /// </summary>
    public WebSocketClient CreateWebSocketClient()
    {
        var client = _server.CreateWebSocketClient();
        client.ConfigureRequest = request => request.HttpContext.Connection.RemoteIpAddress = IPAddress.Loopback;
        return client;
    }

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

    /// <summary>
    /// Signs in as the server's owner (its first admin), with or without a password. On a server with no users yet
    /// it first makes the owner, with no password and the OS user name (or "admin", see <see cref="OwnerName"/>).
    /// In-process only: there is no endpoint for this, so it can't be reached over the network.
    /// </summary>
    /// <param name="deviceId">The device from an earlier sign-in, to sign it in again; null for a new device.</param>
    public Task<LoginResponse> SignInOwner(DeviceInfo device, Guid? deviceId = null, CancellationToken cancellationToken = default) =>
        SignInOwner(device, deviceId, OwnerName.From(Environment.UserName), cancellationToken);

    internal async Task<LoginResponse> SignInOwner(DeviceInfo device, Guid? deviceId, string ownerName,
        CancellationToken cancellationToken)
    {
        await using var scope = App.Services.CreateAsyncScope();
        var auth = scope.ServiceProvider.GetRequiredService<IAuthService>();
        var result = await auth.OwnerLoginAsync(new LocalLoginRequest(device, deviceId), ownerName);
        return new LoginResponse(result.Token, result.Device.Id, DtoMapper.ToUserDto(result.User), result.RefreshToken);
    }

    /// <summary>Sets the owner's first password. False when the owner has one already, or there is no owner.</summary>
    public async Task<bool> SetOwnerPassword(string password, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        await using var scope = App.Services.CreateAsyncScope();
        var context = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var owner = await context.Users
            .Where(u => u.Role == Coral.Database.Models.UserRole.Admin)
            .OrderBy(u => u.CreatedAt)
            .FirstOrDefaultAsync(cancellationToken);
        return owner != null &&
               await scope.ServiceProvider.GetRequiredService<IUserService>().SetFirstPasswordAsync(owner.Id, password);
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await App.StopAsync();
            await App.DisposeAsync();
            // Pooled connections keep the SQLite files open after the host is gone
            SqliteConnection.ClearAllPools();
        }
        finally
        {
            _folderLock.Dispose();
        }
    }
}

/// <summary>The standalone server that has a data folder open, checked to be the one that answers.</summary>
/// <param name="BaseAddress">Where it answers, on this computer.</param>
/// <param name="LocalSignInAvailable">POST /api/auth/local works there: the app can sign in without a password.</param>
public record RunningCoral(Uri BaseAddress, bool LocalSignInAvailable);

public record EmbeddedCoralOptions
{
    /// <summary>
    /// Where the databases and caches live; null for the default (the same folder a standalone server uses).
    /// </summary>
    public string? DataDirectory { get; init; }

    /// <summary>Runs last on the service collection. For tests: replace a service.</summary>
    public Action<IServiceCollection>? ConfigureServices { get; init; }
}

public static class CoralHost
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Starts a Coral server inside this process, with no network listener. Applies migrations first.
    /// </summary>
    /// <param name="dataDirectory">
    /// Where the databases and caches live; null for the default (the same folder a standalone server uses).
    /// Coral's configuration is process-wide: one data folder per process.
    /// </param>
    /// <exception cref="DataFolderInUseException">
    /// Another Coral process has the folder open; nothing in it was written. If it's a standalone server,
    /// <see cref="FindRunningServer"/> gives its address.
    /// </exception>
    public static Task<EmbeddedCoral> StartEmbedded(string? dataDirectory, CancellationToken cancellationToken = default) =>
        StartEmbedded(new EmbeddedCoralOptions { DataDirectory = dataDirectory }, cancellationToken);

    /// <inheritdoc cref="StartEmbedded(string?, CancellationToken)"/>
    public static async Task<EmbeddedCoral> StartEmbedded(EmbeddedCoralOptions options, CancellationToken cancellationToken = default)
    {
        if (options.DataDirectory is { } dataDirectory)
        {
            // Checked before anything is set: the lock is taken on CORAL_Paths__Data
            if (ApplicationConfiguration.IsLoaded
                && Path.GetFullPath(ApplicationConfiguration.AppData) != Path.GetFullPath(dataDirectory))
                throw new InvalidOperationException(
                    $"Coral's configuration was read before StartEmbedded; its data folder is {ApplicationConfiguration.AppData}");
            Environment.SetEnvironmentVariable("CORAL_Paths__Data", dataDirectory);
        }

        var app = CoralServer.Build(new CoralServerOptions { Embedded = true, ConfigureServices = options.ConfigureServices });
        var folderLock = app.Services.GetRequiredService<DataFolderLock>();
        try
        {
            await CoralServer.InitializeDatabases(app);
            await app.StartAsync(cancellationToken);
        }
        catch
        {
            await app.DisposeAsync();
            SqliteConnection.ClearAllPools();
            folderLock.Dispose();
            throw;
        }

        var server = app.GetTestServer();
        // In-process requests come from this machine: mark them so, for anything that allows only local callers
        var handler = server.CreateHandler(context => context.Connection.RemoteIpAddress = IPAddress.Loopback);
        return new EmbeddedCoral(app, server, handler, folderLock);
    }

    /// <summary>
    /// The standalone server that has the data folder open, for the app to use over HTTP (sign in with
    /// POST /api/auth/local). Null when the holder is another built-in server, is still starting, has no address, or
    /// no address answers with the holder's instance id: an old address another program uses now never counts.
    /// https uses the normal certificate checks.
    /// </summary>
    public static async Task<RunningCoral?> FindRunningServer(DataFolderInUseException inUse,
        CancellationToken cancellationToken = default)
    {
        if (inUse.Holder is not { Kind: DataFolderHolderKind.Standalone } holder)
            return null;

        using var http = new HttpClient { Timeout = ProbeTimeout };
        foreach (var address in holder.Addresses)
        {
            if (!Uri.TryCreate(address, UriKind.Absolute, out var baseAddress))
                continue;
            try
            {
                var status = await http.GetFromJsonAsync<AuthStatusResponse>(
                    new Uri(baseAddress, "api/auth/status"), cancellationToken);
                if (status?.InstanceId == holder.InstanceId)
                    return new RunningCoral(baseAddress, status.LocalSignInAvailable);
            }
            catch (Exception e) when (!cancellationToken.IsCancellationRequested
                                      && e is HttpRequestException or TaskCanceledException
                                          or System.Text.Json.JsonException or NotSupportedException)
            {
                // Not this one: try the next address
            }
        }

        return null;
    }
}
