using System.Text;
using System.Threading.Channels;

namespace Coral.Desktop.Services;

/// <summary>
/// Everything the app writes to stderr also goes to "Coral Desktop/logs/coral-desktop.log" in the user's app data
/// folder, each line timestamped. On Windows the app has no console, so this is the only trace of what happened.
/// Writes are queued (any thread: mpv's event thread, the hub, the UI) and appended by one background reader. Past
/// <see cref="MaxBytes"/> the file is moved to coral-desktop.1.log (replacing the last one) and a new one started.
/// </summary>
public sealed class LogFile : IDisposable
{
    public const long DefaultMaxBytes = 5 * 1024 * 1024;

    public static string DefaultDirectory => System.IO.Path.Combine(AppData.Root, "logs");

    private readonly Channel<string> _queue = Channel.CreateUnbounded<string>(new UnboundedChannelOptions { SingleReader = true });
    private readonly Task _writer;
    private long _pending;

    /// <summary>The file the running app logs to (the default one until <see cref="Open"/> is called).</summary>
    public static string CurrentPath { get; private set; } = System.IO.Path.Combine(DefaultDirectory, "coral-desktop.log");

    /// <summary>Where <see cref="Launch"/> writes.</summary>
    public static string LaunchesPath => LaunchesIn(DefaultDirectory);
    private static string LaunchesIn(string directory) => System.IO.Path.Combine(directory, "coral-desktop.launches.log");

    public string Path { get; }
    public long MaxBytes { get; }

    /// <summary>Writes to <paramref name="echo"/> (stderr) and to the file: pass it to <see cref="Console.SetError"/>.</summary>
    public TextWriter Writer { get; }

    private LogFile(string directory, long maxBytes, TextWriter echo)
    {
        Directory.CreateDirectory(directory);
        Path = System.IO.Path.Combine(directory, "coral-desktop.log");
        CurrentPath = Path;
        MaxBytes = maxBytes;
        Writer = TextWriter.Synchronized(new Tee(echo, this));
        _writer = Task.Run(Write);
    }

    public static LogFile Open(string? directory = null, long maxBytes = DefaultMaxBytes, TextWriter? echo = null) =>
        new(directory ?? DefaultDirectory, maxBytes, echo ?? Console.Error);

    private void Enqueue(string text)
    {
        Interlocked.Increment(ref _pending);
        if (!_queue.Writer.TryWrite(text)) Interlocked.Decrement(ref _pending);
    }

    /// <summary>Waits (up to <paramref name="timeout"/>) until everything queued is on disk: before the process dies.</summary>
    public void Flush(TimeSpan timeout)
    {
        var until = DateTime.UtcNow + timeout;
        while (Interlocked.Read(ref _pending) > 0 && DateTime.UtcNow < until) Thread.Sleep(10);
    }

    private async Task Write()
    {
        var atLineStart = true;
        FileStream? file = null;
        StreamWriter? writer = null;
        try
        {
            while (await _queue.Reader.WaitToReadAsync())
            {
                var written = 0;
                while (_queue.Reader.TryRead(out var text))
                {
                    written++;
                    try
                    {
                        if (writer is null || file!.Length >= MaxBytes)
                        {
                            writer?.Dispose();
                            if (file is not null) File.Move(Path, System.IO.Path.ChangeExtension(Path, ".1.log"), overwrite: true);
                            file = new FileStream(Path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                            writer = new StreamWriter(file, new UTF8Encoding(false));
                        }
                        // A timestamp at the start of each line (a text may hold part of one, or several).
                        for (var start = 0; start < text.Length;)
                        {
                            if (atLineStart) writer.Write($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} ");
                            var newline = text.IndexOf('\n', start);
                            var end = newline < 0 ? text.Length : newline + 1;
                            writer.Write(text.AsSpan(start, end - start));
                            atLineStart = newline >= 0;
                            start = end;
                        }
                    }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // Can't log: nowhere to write it. stderr still has it.
                    }
                }
                writer?.Flush();
                Interlocked.Add(ref _pending, -written);
            }
        }
        finally
        {
            writer?.Dispose();
        }
    }

    /// <summary>
    /// One timestamped line in coral-desktop.launches.log, for a launch that doesn't run (another Coral is): the running
    /// one holds coral-desktop.log, and appending to it from a second process could be overwritten.
    /// </summary>
    public static void Launch(string line, string? directory = null)
    {
        try
        {
            var dir = directory ?? DefaultDirectory;
            Directory.CreateDirectory(dir);
            using var file = new FileStream(LaunchesIn(dir), FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
            using var writer = new StreamWriter(file, new UTF8Encoding(false));
            writer.WriteLine($"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff zzz} {line}");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // Can't log: nowhere to write it.
        }
    }

    public void Dispose()
    {
        _queue.Writer.TryComplete();
        _writer.Wait(TimeSpan.FromSeconds(2));
    }

    /// <summary>Passes everything to stderr and queues it for the file.</summary>
    private sealed class Tee(TextWriter echo, LogFile log) : TextWriter
    {
        public override Encoding Encoding => echo.Encoding;

        public override void Write(char value)
        {
            echo.Write(value);
            log.Enqueue(value.ToString());
        }

        public override void Write(string? value)
        {
            if (value is null) return;
            echo.Write(value);
            log.Enqueue(value);
        }

        public override void Write(char[] buffer, int index, int count) => Write(new string(buffer, index, count));

        public override void Flush() => echo.Flush();
    }
}
