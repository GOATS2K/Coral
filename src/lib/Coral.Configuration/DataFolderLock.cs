using System.Net;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coral.Configuration;

[JsonConverter(typeof(JsonStringEnumConverter<DataFolderHolderKind>))]
public enum DataFolderHolderKind
{
    /// <summary>The standalone server (Coral.Api), reachable at its addresses.</summary>
    [JsonStringEnumMemberName("standalone")]
    Standalone,

    /// <summary>The server built into Coral Desktop. It has no address.</summary>
    [JsonStringEnumMemberName("embedded")]
    Embedded,
}

/// <summary>
/// What <c>coral.server.json</c> says about the process that has a data folder open.
/// </summary>
/// <param name="InstanceId">A new random id for each start. The server answers it at GET /api/auth/status (no sign-in needed).</param>
/// <param name="Addresses">Where the server listens, loopback http first. Empty for a built-in server.</param>
public record DataFolderHolder(
    DataFolderHolderKind Kind,
    int Pid,
    string InstanceId,
    DateTime StartedAt,
    IReadOnlyList<string> Addresses);

/// <summary>Another Coral process has this data folder open. Nothing in the folder was changed.</summary>
public sealed class DataFolderInUseException(string folder, DataFolderHolder? holder)
    : Exception($"Another Coral server is using the data folder {folder}.")
{
    public string Folder { get; } = folder;

    /// <summary>The holder's server file, or null when there is none yet (a server that is still starting).</summary>
    public DataFolderHolder? Holder { get; } = holder;
}

/// <summary>
/// One Coral process per data folder: the standalone server and the server built into Coral Desktop share the same
/// folder, and only one may have the databases open. The holder keeps <c>coral.lock</c> open with
/// <see cref="FileShare.None"/>: Windows refuses a second open, and .NET on Linux and macOS takes
/// flock(LOCK_EX | LOCK_NB) for it. The OS drops the lock when the process ends, also after a crash, so a crash
/// never leaves the folder blocked. The lock file itself is never deleted, so there is no race between unlink and
/// open.
/// <para>
/// Windows doesn't let others read a file opened with FileShare.None, so the holder writes what others need to know
/// (<see cref="DataFolderHolder"/>) to a second file, <c>coral.server.json</c>. It is read only while the lock is
/// held: an old file left by a crash is ignored, and deleted by the next holder.
/// </para>
/// </summary>
public sealed class DataFolderLock : IDisposable
{
    public const string LockFileName = "coral.lock";
    public const string ServerFileName = "coral.server.json";

    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly FileStream _lockFile;
    private readonly DateTime _startedAt = DateTime.UtcNow;
    private int _disposed;

    private DataFolderLock(string folder, FileStream lockFile)
    {
        Folder = folder;
        _lockFile = lockFile;
    }

    public string Folder { get; }

    /// <summary>A new random id for each start, written to the server file and answered by GET /api/auth/status.</summary>
    public string InstanceId { get; } = Guid.NewGuid().ToString("N");

    private string ServerFile => ServerFilePath(Folder);

    private static string ServerFilePath(string folder) => Path.Combine(folder, ServerFileName);

    /// <summary>
    /// Takes the data folder for this process. Creates the folder if it doesn't exist; writes nothing else.
    /// </summary>
    /// <exception cref="DataFolderInUseException">Another process has it.</exception>
    public static DataFolderLock Acquire(string folder)
    {
        folder = Path.GetFullPath(folder);
        Directory.CreateDirectory(folder);
        FileStream lockFile;
        try
        {
            lockFile = new FileStream(Path.Combine(folder, LockFileName), FileMode.OpenOrCreate, FileAccess.ReadWrite,
                FileShare.None);
        }
        catch (IOException e) when (IsSharingViolation(e))
        {
            throw new DataFolderInUseException(folder, ReadHolder(folder));
        }

        // Left by a holder that crashed: its addresses are no longer true
        File.Delete(ServerFilePath(folder));
        return new DataFolderLock(folder, lockFile);
    }

    /// <summary>Writes the server file, once the server has started and knows its addresses.</summary>
    public void WriteServerFile(DataFolderHolderKind kind, IEnumerable<string> addresses)
    {
        var holder = new DataFolderHolder(kind, Environment.ProcessId, InstanceId, _startedAt,
            kind == DataFolderHolderKind.Embedded ? [] : OrderAddresses(addresses));
        ApplicationConfiguration.WriteOwnerOnly(ServerFile, JsonSerializer.Serialize(holder, JsonOptions));
    }

    /// <summary>Removes the server file: the server is stopping and no longer answers.</summary>
    public void DeleteServerFile() => File.Delete(ServerFile);

    /// <summary>The server file of a folder, or null when it is missing or can't be read.</summary>
    public static DataFolderHolder? ReadHolder(string folder)
    {
        try
        {
            using var stream = new FileStream(ServerFilePath(folder), FileMode.Open, FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            var holder = JsonSerializer.Deserialize<DataFolderHolder>(stream, JsonOptions);
            return holder is { InstanceId: not null, Addresses: not null } ? holder : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    /// <summary>
    /// The addresses another program on this computer can use: a wildcard host (0.0.0.0, [::], *, +) becomes the
    /// loopback address; loopback http first, then loopback https, then the rest.
    /// </summary>
    public static IReadOnlyList<string> OrderAddresses(IEnumerable<string> addresses) =>
        addresses
            .Select(Reachable)
            .OfType<Uri>()
            .Select(uri => uri.GetLeftPart(UriPartial.Authority))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Select((address, index) => new { address, index, rank = Rank(new Uri(address)) })
            .OrderBy(a => a.rank)
            .ThenBy(a => a.index)
            .Select(a => a.address)
            .ToList();

    private static Uri? Reachable(string address)
    {
        // Uri can't parse the wildcards Kestrel accepts (http://*:5000, http://+:5000)
        var text = address.Replace("://*", "://0.0.0.0").Replace("://+", "://0.0.0.0");
        if (!Uri.TryCreate(text, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
            return null;

        var host = uri.Host.Trim('[', ']');
        if (IPAddress.TryParse(host, out var ip) && (ip.Equals(IPAddress.Any) || ip.Equals(IPAddress.IPv6Any)))
        {
            var builder = new UriBuilder(uri) { Host = ip.Equals(IPAddress.Any) ? "127.0.0.1" : "[::1]" };
            return builder.Uri;
        }

        return uri;
    }

    private static int Rank(Uri uri)
    {
        var loopback = uri.IsLoopback;
        return (loopback, uri.Scheme) switch
        {
            (true, "http") => 0,
            (true, _) => 1,
            _ => 2,
        };
    }

    /// <summary>
    /// Windows: ERROR_SHARING_VIOLATION or ERROR_LOCK_VIOLATION. Linux and macOS: flock's EWOULDBLOCK, which .NET
    /// gives as the raw errno (11 on Linux, 35 on macOS and the BSDs).
    /// </summary>
    private static bool IsSharingViolation(IOException e)
    {
        if (OperatingSystem.IsWindows())
            return (e.HResult & 0xFFFF) is 32 or 33;
        return e.HResult == (OperatingSystem.IsLinux() ? 11 : 35);
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
            return;
        try
        {
            DeleteServerFile();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            // The next holder deletes it
        }

        _lockFile.Dispose();
    }
}
