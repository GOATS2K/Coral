using Coral.Desktop.Services;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Desktop.Playback;

/// <summary>SignalR over WebSockets, signed in with the API's bearer token; reconnects on its own.</summary>
internal static class HubConnections
{
    /// <param name="local">
    /// The library on this computer: requests go through its handler, and WebSockets connect in-process (or to the
    /// Coral server on the same data folder). Null: a server over the network.
    /// </param>
    /// <param name="transports">The transports to use (null: SignalR picks, WebSockets first).</param>
    public static HubConnection Build(Uri hub, Func<Task<string?>> token, ThisComputer? local, HttpTransportType? transports = null) =>
        new HubConnectionBuilder()
            .WithUrl(hub, o =>
            {
                o.AccessTokenProvider = token;
                if (transports is { } t) o.Transports = t;
                if (local is null) return;
                o.HttpMessageHandlerFactory = _ => local.Handler;
                o.WebSocketFactory = local.ConnectWebSocket;
            })
            .AddJsonProtocol(SignalRPlaybackHub.Json)
            .ConfigureLogging(l => l.SetMinimumLevel(LogLevel.Error).AddProvider(new ErrorLog()))
            .WithAutomaticReconnect(new Forever())
            .Build();

    /// <summary>
    /// The first connect isn't covered by automatic reconnect: keeps trying until it works or it's told to stop.
    /// Returns how many tries failed first.
    /// </summary>
    public static async Task<int> Start(HubConnection connection, string name, CancellationToken ct)
    {
        for (var failed = 0; ; failed++)
        {
            try
            {
                await connection.StartAsync(ct);
                return failed;
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                Console.Error.WriteLine($"[Coral] {name}: {e.Message}");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    /// <summary>SignalR drops a message it can't read, and says so only here.</summary>
    private sealed class ErrorLog : ILoggerProvider, ILogger
    {
        public ILogger CreateLogger(string categoryName) => this;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (IsEnabled(logLevel)) Console.Error.WriteLine($"[Coral] hub: {formatter(state, exception)} {exception}");
        }

        public void Dispose()
        {
        }
    }

    /// <summary>Retries every 0, 2, 5, then 10 seconds, for as long as the app runs.</summary>
    private sealed class Forever : IRetryPolicy
    {
        public TimeSpan? NextRetryDelay(RetryContext context) => context.PreviousRetryCount switch
        {
            0 => TimeSpan.Zero,
            1 => TimeSpan.FromSeconds(2),
            2 => TimeSpan.FromSeconds(5),
            _ => TimeSpan.FromSeconds(10),
        };
    }
}
