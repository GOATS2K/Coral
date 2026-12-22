using System.Text.Json;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

/// <summary>A signed-in session: the server, the user and the device's token pair.</summary>
public sealed record StoredSession(string Server, string Username, Guid DeviceId, string AccessToken, string? RefreshToken);

/// <summary>Remembers the session between launches, in the user's app-data folder ("Coral Desktop", apart from the server's "Coral").</summary>
/// <param name="file">session.json for a server; this-computer.json for the library on this computer.</param>
public sealed class SessionStore(string? directory = null, string file = "session.json")
{
    /// <summary>The folder session.json lives in.</summary>
    public string Folder { get; } = directory ?? AppData.Root;

    private string _path => Path.Combine(Folder, file);

    public StoredSession? Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<StoredSession>(File.ReadAllText(_path), CoralApi.Json) : null;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] couldn't read the session: {e.Message}");
            return null;
        }
    }

    public void Save(StoredSession? session)
    {
        try
        {
            if (session is null)
            {
                File.Delete(_path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(session, CoralApi.Json));
            // The tokens are the user's credentials: readable by them only.
            if (!System.OperatingSystem.IsWindows())
                File.SetUnixFileMode(_path, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] couldn't save the session: {e.Message}");
        }
    }
}
