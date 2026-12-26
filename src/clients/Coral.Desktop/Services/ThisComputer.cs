using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Threading.Channels;
using Coral.Api;
using Coral.Configuration;
using Coral.Desktop.Api;
using Microsoft.AspNetCore.Http.Connections.Client;

namespace Coral.Desktop.Services;

/// <summary>Where the library on this computer is served from. Each connection has its own owner token.</summary>
public abstract record LocalConnection
{
    /// <summary>This connection's sign-in, in memory only: never sent to another connection, never saved.</summary>
    internal OwnerToken Token { get; } = new();
}

/// <summary>Coral's built-in server, in this process, with no network port.</summary>
public sealed record EmbeddedConnection(EmbeddedCoral Coral) : LocalConnection
{
    public HttpMessageInvoker Invoker { get; } = new(Coral.Handler, disposeHandler: false);
}

/// <summary>A Coral server that already had the data folder open, checked to be the one that answers.</summary>
public sealed record RunningConnection(Uri Address, bool LocalSignInAvailable) : LocalConnection;

/// <summary>Why the library on this computer can't open.</summary>
public enum LocalProblem
{
    None,
    /// <summary>Another Coral has the data folder, and it can't be reached (another built-in server).</summary>
    InUse,
    /// <summary>The built-in server failed to start.</summary>
    StartFailed,
}

/// <summary>A start: the connection, or why there is none.</summary>
public sealed record LocalStart(LocalConnection? Connection, LocalProblem Problem)
{
    public bool Ok => Connection is not null;
}

/// <summary>Seams for tests: how the built-in server starts and how a running holder is found.</summary>
public sealed record ThisComputerOptions
{
    public Func<CancellationToken, Task<EmbeddedCoral>> StartEmbedded { get; init; } =
        ct => CoralHost.StartEmbedded(new EmbeddedCoralOptions(), ct);

    public Func<DataFolderInUseException, CancellationToken, Task<RunningCoral?>> FindRunning { get; init; } =
        (e, ct) => CoralHost.FindRunningServer(e, ct);

    /// <summary>For tests: told of every request the handler sends, with its connection and the token it carries.</summary>
    public Action<LocalConnection, string?>? Sent { get; init; }
}

/// <summary>
/// The library on this computer: Coral's built-in server, or a Coral server that already runs on the same data
/// folder. Requests to <see cref="Base"/> go through <see cref="Handler"/>, which waits for the start and then sends
/// them in-process or to the running server's address. One loop (fed by a channel) starts and stops the server; the
/// current connection is swapped in one step, so there are no locks.
/// </summary>
public sealed class ThisComputer : IAsyncDisposable
{
    public const string Host = "this-computer.coral.invalid";

    /// <summary>The API base of the library on this computer (.invalid never resolves, so nothing else answers it).</summary>
    public static readonly Uri Base = new($"http://{Host}/");

    public static bool IsBase(Uri uri) => uri.IdnHost.Equals(Host, StringComparison.OrdinalIgnoreCase);

    private readonly ThisComputerOptions _options;
    private readonly Channel<Func<Task>> _work = Channel.CreateUnbounded<Func<Task>>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _loop;
    private volatile TaskCompletionSource<LocalConnection> _ready = NewReady();

    public ThisComputer(ThisComputerOptions? options = null)
    {
        _options = options ?? new ThisComputerOptions();
        Handler = new ThisComputerHandler(this);
        _loop = Task.Run(async () =>
        {
            await foreach (var work in _work.Reader.ReadAllAsync())
                await work();
        });
    }

    /// <summary>Sends requests for <see cref="Base"/> to the current connection, once there is one.</summary>
    public HttpMessageHandler Handler { get; }

    /// <summary>The connection, once started; null while starting, after a failed start and after Stop.</summary>
    public LocalConnection? Current => _ready.Task is { IsCompletedSuccessfully: true } t ? t.Result : null;

    /// <summary>The built-in server runs in this process.</summary>
    public bool IsEmbedded => Current is EmbeddedConnection;

    /// <summary>
    /// The address of the Coral server that already had the data folder; null with the built-in one. For mpv, which
    /// opens links itself: only <see cref="Handler"/> answers <see cref="Base"/>.
    /// </summary>
    public Uri? RunningServer => (Current as RunningConnection)?.Address;

    /// <summary>Waits for a connection (a failed start fails the wait, as an unreachable server would).</summary>
    internal Task<LocalConnection> Ready(CancellationToken ct) => _ready.Task.WaitAsync(ct);

    /// <summary>
    /// Opens the library: first a Coral server that already has the data folder (connect to it), else the built-in
    /// server. A connection that still works is kept. A running server that stopped is replaced by the built-in one.
    /// </summary>
    public Task<LocalStart> Start(CancellationToken ct = default) => Enqueue(() => DoStart(ct));

    /// <summary>Stops the built-in server (workers, databases, the data folder lock). Requests wait for the next start.</summary>
    public Task Stop() => Enqueue(async () =>
    {
        await DoStop();
        return true;
    });

    /// <summary>A track’s file, for mpv to open, once the library is open; null without the built-in server or for an unknown track.</summary>
    public async Task<string?> FileOf(Guid trackId, CancellationToken ct = default) =>
        await Ready(ct) is EmbeddedConnection e ? await e.Coral.GetLocalFile(trackId, ct) : null;

    /// <summary>
    /// This device on the library on this computer: sent with every sign-in, so the server signs the same device in
    /// again (one device, its old session replaced). Kept by the app with its preferences; it is no secret.
    /// </summary>
    public Guid? DeviceId { get; set; }

    private int _signIns;

    /// <summary>How many sign-ins were made (for tests).</summary>
    internal int SignIns => Volatile.Read(ref _signIns);

    internal ThisComputerOptions Options => _options;

    /// <summary>
    /// Signs in as the library's owner on the current connection, or gives the sign-in already made on it (requests
    /// share one). The token stays in memory with the connection. Throws <see cref="CoralApiException"/> (403) when a
    /// running server turned local sign-in off.
    /// </summary>
    public async Task<LoginResponse> SignIn(CancellationToken ct = default)
    {
        var connection = await Ready(ct);
        return await connection.Token.Get(() => SignInOn(connection), stale: null).WaitAsync(ct);
    }

    /// <summary>
    /// The API's local sign-in (POST /api/auth/local) on <paramref name="connection"/>: in-process on the built-in
    /// server, over HTTP on a running one. The built-in server makes the owner on the first start (409, no user yet), and
    /// signs the owner in itself when local sign-in is turned off (403).
    /// </summary>
    private async Task<LoginResponse> SignInOn(LocalConnection connection)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        Interlocked.Increment(ref _signIns);
        LoginResponse login;
        switch (connection)
        {
            case EmbeddedConnection e:
                try
                {
                    login = await CoralApi.LocalLogin(e.Coral.BaseAddress, DeviceId, e.Coral.Handler);
                }
                catch (CoralApiException x) when (x.NeedsSetup || x.Status == HttpStatusCode.Forbidden)
                {
                    Console.Error.WriteLine($"[Coral] signing in as the owner: {x.Message}");
                    login = await OwnerSignIn(e);
                }
                break;
            case RunningConnection r:
                login = await CoralApi.LocalLogin(r.Address, DeviceId);
                break;
            default:
                throw new InvalidOperationException("No connection");
        }
        DeviceId = login.DeviceId;
        Console.Error.WriteLine($"[Coral] signed in to the library on this computer in {clock.ElapsedMilliseconds} ms");
        return login;
    }

    /// <summary>In-process only: makes the owner (no password) when there is none, then signs in.</summary>
    private async Task<LoginResponse> OwnerSignIn(EmbeddedConnection e)
    {
        var device = new Coral.Dto.Auth.DeviceInfo(CoralApi.DeviceName(), Coral.Database.Models.DeviceType.Native,
            Enum.Parse<Coral.Database.Models.OperatingSystem>(CoralApi.CurrentOs().ToString()));
        var r = await e.Coral.SignInOwner(device, DeviceId);
        return new LoginResponse
        {
            AccessToken = r.AccessToken,
            RefreshToken = r.RefreshToken,
            DeviceId = r.DeviceId,
            User = new UserDto
            {
                Id = r.User.Id,
                Username = r.User.Username,
                Role = Enum.Parse<UserRole>(r.User.Role.ToString()),
                HasPassword = r.User.HasPassword,
            },
        };
    }

    /// <summary>The owner token on <paramref name="connection"/> (a new sign-in when <paramref name="stale"/> is its token).</summary>
    internal Task<LoginResponse> TokenOn(LocalConnection connection, string? stale) =>
        connection.Token.Get(() => SignInOn(connection), stale);

    /// <summary>For SignalR's WebSocketFactory: a WebSocket to the hub on the current connection, the token in the query.</summary>
    public async ValueTask<WebSocket> ConnectWebSocket(WebSocketConnectionContext context, CancellationToken ct)
    {
        var connection = await Ready(ct);
        // This connection's own token (the hub reads it from the query on WebSockets).
        var token = (await connection.Token.Get(() => SignInOn(connection), stale: null).WaitAsync(ct)).AccessToken;
        var query = context.Uri.Query.TrimStart('?');
        if (token is { Length: > 0 }) query = $"{query}{(query.Length > 0 ? "&" : "")}access_token={Uri.EscapeDataString(token)}";
        switch (connection)
        {
            case EmbeddedConnection e:
                var inProcess = Rebase(context.Uri, e.Coral.BaseAddress, webSocket: true);
                return await e.Coral.CreateWebSocketClient().ConnectAsync(new UriBuilder(inProcess) { Query = query }.Uri, ct);
            case RunningConnection r:
                var socket = new ClientWebSocket();
                await socket.ConnectAsync(new UriBuilder(Rebase(context.Uri, r.Address, webSocket: true)) { Query = query }.Uri, ct);
                return socket;
            default:
                throw new InvalidOperationException("No connection");
        }
    }

    /// <summary>The same path and query on another server (http becomes ws for WebSockets).</summary>
    internal static Uri Rebase(Uri uri, Uri server, bool webSocket = false)
    {
        var scheme = server.Scheme;
        if (webSocket) scheme = scheme == Uri.UriSchemeHttps ? "wss" : "ws";
        return new UriBuilder(uri) { Scheme = scheme, Host = server.Host, Port = server.Port }.Uri;
    }

    private async Task<T> Enqueue<T>(Func<Task<T>> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        await _work.Writer.WriteAsync(async () =>
        {
            try { done.TrySetResult(await work()); }
            catch (Exception e) { done.TrySetException(e); }
        }).ConfigureAwait(false);
        return await done.Task.ConfigureAwait(false);
    }

    private static TaskCompletionSource<LocalConnection> NewReady() => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private async Task<LocalStart> DoStart(CancellationToken ct)
    {
        switch (Current)
        {
            case EmbeddedConnection e:
                return new LocalStart(e, LocalProblem.None);
            case RunningConnection r when await Answers(r.Address, ct):
                return new LocalStart(r, LocalProblem.None);
        }
        if (_ready.Task.IsCompleted) _ready = NewReady();
        var ready = _ready;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            var coral = await _options.StartEmbedded(ct);
            Console.Error.WriteLine($"[Coral] built-in server started in {clock.Elapsed.TotalSeconds:0.00} s ({coral.DataFolder})");
            var embedded = new EmbeddedConnection(coral);
            ready.TrySetResult(embedded);
            return new LocalStart(embedded, LocalProblem.None);
        }
        catch (DataFolderInUseException inUse)
        {
            if (await _options.FindRunning(inUse, ct) is { } found)
            {
                Console.Error.WriteLine($"[Coral] a Coral server has the data folder: using it at {found.BaseAddress}");
                var running = new RunningConnection(found.BaseAddress, found.LocalSignInAvailable);
                ready.TrySetResult(running);
                return new LocalStart(running, LocalProblem.None);
            }
            Console.Error.WriteLine($"[Coral] the data folder is in use and its holder can't be reached: {inUse.Message}");
            ready.TrySetException(new HttpRequestException(inUse.Message, inUse));
            return new LocalStart(null, LocalProblem.InUse);
        }
        catch (Exception e) when (!ct.IsCancellationRequested)
        {
            Console.Error.WriteLine($"[Coral] the built-in server didn't start: {e}");
            ready.TrySetException(new HttpRequestException("The built-in server didn't start.", e));
            return new LocalStart(null, LocalProblem.StartFailed);
        }
    }

    private static async Task<bool> Answers(Uri address, CancellationToken ct)
    {
        try
        {
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(2));
            await CoralApi.Status(address, ct: timeout.Token);
            return true;
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] the Coral server at {address}: {e.Message}");
            return false;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            Console.Error.WriteLine($"[Coral] the Coral server at {address} didn't answer in time");
            return false;
        }
    }

    private async Task DoStop()
    {
        var current = Current;
        _ready = NewReady();
        if (current is EmbeddedConnection e)
        {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            e.Invoker.Dispose();
            await e.Coral.DisposeAsync();
            Console.Error.WriteLine($"[Coral] built-in server stopped in {clock.Elapsed.TotalSeconds:0.00} s");
        }
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            await Stop().ConfigureAwait(false);
        }
        finally
        {
            _work.Writer.TryComplete();
            await _loop.ConfigureAwait(false);
        }
    }
}

/// <summary>
/// One connection's owner token: one sign-in at a time, shared by every request that waits for it. Swapped in one step
/// (compare-and-swap), so there are no locks.
/// </summary>
internal sealed class OwnerToken
{
    private Task<LoginResponse>? _current;

    /// <summary>
    /// The current sign-in, or a new one when there is none, the last one failed, or its token is
    /// <paramref name="stale"/> (the server answered 401 to it). Requests that saw the same stale token share one sign-in.
    /// </summary>
    public Task<LoginResponse> Get(Func<Task<LoginResponse>> signIn, string? stale)
    {
        while (true)
        {
            var current = Volatile.Read(ref _current);
            if (current is not null && !current.IsFaulted && !current.IsCanceled
                && (stale is null || !current.IsCompletedSuccessfully || current.Result.AccessToken != stale))
                return current;
            var fresh = new TaskCompletionSource<LoginResponse>(TaskCreationOptions.RunContinuationsAsynchronously);
            if (Interlocked.CompareExchange(ref _current, fresh.Task, current) != current) continue;
            Run(signIn, fresh).Forget();
            return fresh.Task;
        }
    }

    private static async Task Run(Func<Task<LoginResponse>> signIn, TaskCompletionSource<LoginResponse> done)
    {
        try { done.TrySetResult(await signIn()); }
        catch (Exception e) { done.TrySetException(e); }
    }
}

/// <summary>
/// Sends a request for <see cref="ThisComputer.Base"/> to the current connection, once there is one, with that
/// connection's owner token. A 401 signs in again on the same connection (once for all waiting requests) and sends
/// the request again.
/// </summary>
internal sealed class ThisComputerHandler(ThisComputer owner) : HttpMessageHandler
{
    private readonly HttpMessageInvoker _network = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) });

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        var connection = await owner.Ready(ct);
        // Sent twice on a 401: read the body once.
        var body = request.Content is null ? null : await request.Content.ReadAsByteArrayAsync(ct);
        LoginResponse login;
        try
        {
            login = await owner.TokenOn(connection, stale: null).WaitAsync(ct);
        }
        catch (CoralApiException e) when (e.Status is { } status)
        {
            return Refused(status, e);
        }
        catch (CoralApiException e)
        {
            // Unreachable: as any request that can't reach a server.
            throw new HttpRequestException(e.Message, e);
        }
        var response = await Send(connection, request, body, login.AccessToken, ct);
        if (response.StatusCode != HttpStatusCode.Unauthorized) return response;
        response.Dispose();
        try
        {
            login = await owner.TokenOn(connection, stale: login.AccessToken).WaitAsync(ct);
        }
        catch (CoralApiException e) when (e.Status is { } status)
        {
            return Refused(status, e);
        }
        catch (CoralApiException e)
        {
            // Unreachable: as any request that can't reach a server.
            throw new HttpRequestException(e.Message, e);
        }
        return await Send(connection, request, body, login.AccessToken, ct);
    }

    /// <summary>A sign-in the server refused (local sign-in off on a running server): its answer, for the API client.</summary>
    private static HttpResponseMessage Refused(HttpStatusCode status, CoralApiException e) =>
        new(status) { Content = JsonContent.Create(e.Error, options: CoralApi.Json) };

    private async Task<HttpResponseMessage> Send(LocalConnection connection, HttpRequestMessage original, byte[]? body, string? token,
        CancellationToken ct)
    {
        var server = connection switch
        {
            EmbeddedConnection e => e.Coral.BaseAddress,
            RunningConnection r => r.Address,
            _ => throw new HttpRequestException("No connection"),
        };
        var request = new HttpRequestMessage(original.Method, ThisComputer.Rebase(original.RequestUri!, server)) { Version = original.Version };
        foreach (var header in original.Headers)
            request.Headers.TryAddWithoutValidation(header.Key, header.Value);
        if (body is not null)
        {
            request.Content = new ByteArrayContent(body);
            foreach (var header in original.Content!.Headers)
                request.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }
        request.Headers.Authorization = token is null ? null : new AuthenticationHeaderValue("Bearer", token);
        owner.Options.Sent?.Invoke(connection, token);
        return connection is EmbeddedConnection embedded
            ? await embedded.Invoker.SendAsync(request, ct)
            : await _network.SendAsync(request, ct);
    }

    /// <summary>
    /// Lives as long as the app: the API client, covers and SignalR (which disposes the handler it is given when a
    /// hub connection stops) all share it.
    /// </summary>
    protected override void Dispose(bool disposing) { }
}
