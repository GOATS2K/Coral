using System.IO.Pipes;

namespace Coral.Desktop.Services;

/// <summary>
/// One Coral per user (and data folder), across login sessions: the first launch owns a global named mutex and listens on a named pipe; a later launch only asks it, over
/// the pipe, to bring its window forward, then exits. One process owns the app's data (and, later, the embedded server).
/// </summary>
public sealed class SingleInstance : IDisposable
{
    public const string DefaultName = "Coral.Desktop";

    private readonly Mutex _mutex;
    private readonly string _pipe;
    private readonly CancellationTokenSource _stop = new();

    private SingleInstance(Mutex mutex, string pipe)
    {
        _mutex = mutex;
        _pipe = pipe;
    }

    /// <summary>
    /// Per user, and short: on macOS and Linux the pipe is a socket in TMPDIR, whose whole path must fit 104 characters.
    /// </summary>
    private static string Scoped(string name) =>
        "Coral-" + Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"{name}|{Environment.UserName}")))[..8];

    /// <summary>For tests: replaces taking the mutex, which can throw (one held by a Coral started as administrator).</summary>
    internal static Func<SingleInstance?>? Override { get; set; }

    /// <summary>This process is the one Coral, or null when another already is.</summary>
    public static SingleInstance? TryAcquire(string name = DefaultName)
    {
        if (Override is { } fake) return fake();
        var scoped = Scoped(name);
        // Global\: one Coral across all of the user's login sessions (a second terminal, setsid, RDP). Without it .NET
        // scopes the mutex to the session on Unix; it stays per user there (CoreCLR's user-scoped named mutexes), and
        // the name itself is per user and per data folder.
        var mutex = new Mutex(initiallyOwned: true, @"Global\" + scoped, out var created);
        if (created) return new SingleInstance(mutex, scoped);
        mutex.Dispose();
        return null;
    }

    /// <summary>
    /// Asks the running Coral to show its window, and waits for it to answer. False when it couldn't be reached. On macOS
    /// and Linux a connection can land in the backlog of a listener that is just closing, and its byte is lost: no
    /// answer means try again.
    /// </summary>
    public static bool SignalExisting(string name = DefaultName, int timeoutMs = 2000)
    {
        for (var attempt = 0; attempt < 3; attempt++)
        {
            try
            {
                using var client = new NamedPipeClientStream(".", Scoped(name), PipeDirection.InOut);
                client.Connect(timeoutMs);
                client.WriteByte(1);
                client.Flush();
                using var answered = new CancellationTokenSource(timeoutMs);
                var buffer = new byte[1];
                if (client.ReadAsync(buffer, answered.Token).AsTask().GetAwaiter().GetResult() == 1) return true;
            }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException)
            {
                Console.Error.WriteLine($"[Coral] couldn't reach the running Coral: {e.Message}");
                if (e is TimeoutException) return false; // nobody is listening
            }
        }
        return false;
    }

    /// <summary>
    /// The loop that answers other launches. It owns every pipe and closes them when it ends, after <see cref="Dispose"/>.
    /// Completed when Listen never ran.
    /// </summary>
    internal Task Served { get; private set; } = Task.CompletedTask;

    /// <summary>
    /// Calls <paramref name="activate"/> (on the pipe's thread) whenever another launch asks, and answers it. A new
    /// server stream takes connections from its constructor (Windows: CreateNamedPipe; macOS and Linux: a listening
    /// socket), so the first pipe is open when this returns, however long the thread pool takes to start the loop.
    /// </summary>
    public void Listen(Action activate)
    {
        if (_stop.IsCancellationRequested) return;
        var first = TryOpen();
        Served = Task.Run(() => Serve(first, activate));
    }

    /// <summary>
    /// Two instances: the next pipe opens before the answered one closes, so there is always one to connect to. On
    /// macOS and Linux both share one listening socket, so a launch waiting in its backlog keeps its place.
    /// </summary>
    private NamedPipeServerStream? TryOpen()
    {
        try
        {
            return new NamedPipeServerStream(_pipe, PipeDirection.InOut, 2, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        }
        catch (Exception e)
        {
            // Any error here (IOException, UnauthorizedAccessException when another account holds the name, ...)
            // only turns off the second-launch signal: the app must still start.
            Console.Error.WriteLine($"[Coral] single-instance pipe: {e.Message}");
            return null;
        }
    }

    /// <summary>Owns <paramref name="server"/> and every pipe after it, and closes them on every way out.</summary>
    private async Task Serve(NamedPipeServerStream? server, Action activate)
    {
        NamedPipeServerStream? next = null;
        try
        {
            while (!_stop.IsCancellationRequested)
            {
                server ??= TryOpen();
                if (server == null) return; // it failed twice in a row: stop, so a lasting error doesn't spin
                try
                {
                    await server.WaitForConnectionAsync(_stop.Token);
                    next = TryOpen();
                    var buffer = new byte[1];
                    if (await server.ReadAsync(buffer, _stop.Token) == 1)
                    {
                        activate();
                        await server.WriteAsync(buffer, _stop.Token);
                        await server.FlushAsync(_stop.Token);
                    }
                }
                catch (OperationCanceledException)
                {
                }
                catch (IOException e)
                {
                    if (!_stop.IsCancellationRequested) Console.Error.WriteLine($"[Coral] single-instance pipe: {e.Message}");
                }
                server.Dispose();
                server = next;
                next = null;
            }
        }
        finally
        {
            server?.Dispose();
            next?.Dispose();
        }
    }

    /// <summary>Stops the loop, which then closes its pipes (<see cref="Served"/>), and frees the name for the next Coral.</summary>
    public void Dispose()
    {
        _stop.Cancel();
        _mutex.Dispose();
    }
}
