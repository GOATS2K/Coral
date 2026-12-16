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

    /// <summary>This process is the one Coral, or null when another already is.</summary>
    public static SingleInstance? TryAcquire(string name = DefaultName)
    {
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
    /// Calls <paramref name="activate"/> (on the pipe's thread) whenever another launch asks, and answers it. The first
    /// pipe is open when this returns (a new server stream accepts connections), so a launch right after it connects
    /// even when the thread pool is slow to start the loop.
    /// </summary>
    public void Listen(Action activate)
    {
        NamedPipeServerStream? first = null;
        try
        {
            first = Open();
        }
        catch (IOException e)
        {
            Console.Error.WriteLine($"[Coral] single-instance pipe: {e.Message}");
        }
        _ = Task.Run(() => Serve(first, activate));
    }

    private NamedPipeServerStream Open() =>
        new(_pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);

    private async Task Serve(NamedPipeServerStream? next, Action activate)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var server = next ?? Open();
                next = null;
                await server.WaitForConnectionAsync(_stop.Token);
                var buffer = new byte[1];
                if (await server.ReadAsync(buffer, _stop.Token) == 0) continue;
                activate();
                await server.WriteAsync(buffer, _stop.Token);
                await server.FlushAsync(_stop.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException e)
            {
                Console.Error.WriteLine($"[Coral] single-instance pipe: {e.Message}");
            }
        }
        if (next != null) await next.DisposeAsync();
    }

    public void Dispose()
    {
        _stop.Cancel();
        _mutex.Dispose();
    }
}
