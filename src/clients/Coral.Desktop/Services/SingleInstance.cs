using System.IO.Pipes;

namespace Coral.Desktop.Services;

/// <summary>
/// One Coral per user: the first launch owns a named mutex and listens on a named pipe; a later launch only asks it, over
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
        var mutex = new Mutex(initiallyOwned: true, scoped, out var created);
        if (created) return new SingleInstance(mutex, scoped);
        mutex.Dispose();
        return null;
    }

    /// <summary>Asks the running Coral to show its window. False when it couldn't be reached.</summary>
    public static bool SignalExisting(string name = DefaultName, int timeoutMs = 2000)
    {
        try
        {
            using var client = new NamedPipeClientStream(".", Scoped(name), PipeDirection.Out);
            client.Connect(timeoutMs);
            client.WriteByte(1);
            client.Flush();
            return true;
        }
        catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] couldn't reach the running Coral: {e.Message}");
            return false;
        }
    }

    /// <summary>Calls <paramref name="activate"/> (on the pipe's thread) whenever another launch asks.</summary>
    public void Listen(Action activate) => _ = Task.Run(async () =>
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(_pipe, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
                await server.WaitForConnectionAsync(_stop.Token);
                var buffer = new byte[1];
                if (await server.ReadAsync(buffer, _stop.Token) > 0) activate();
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
    });

    public void Dispose()
    {
        _stop.Cancel();
        _mutex.Dispose();
    }
}
