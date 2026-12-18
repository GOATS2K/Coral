using System.Text.Json;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

public enum Appearance { System, Light, Dark }

/// <summary>How keys show on rows and in Track details: Camelot ("8A") or Traditional ("A minor").</summary>
public enum KeyNotation { Camelot, Traditional }

/// <summary>
/// What the app remembers apart from the session: the server address (kept after Sign out), the appearance and
/// the streaming quality (null bitrate: Original), New downloads and the download folder (null: ~/Music/Coral), and
/// each screen's sort order (it used to reset on every visit), and Settings › Key and BPM (both columns off, Camelot).
/// </summary>
public sealed record Preferences(string? Server = null, Appearance Appearance = Appearance.System, int? Bitrate = null,
    DownloadQuality NewDownloads = DownloadQuality.Ask, string? DownloadLocation = null,
    IReadOnlyList<string>? DownloadedOnly = null, IReadOnlyDictionary<string, string>? Sorts = null, double? Volume = null,
    bool ShowKey = false, bool ShowBpm = false, KeyNotation KeyNotation = KeyNotation.Camelot);

/// <summary>prefs.json next to session.json; unlike the session it survives Sign out.</summary>
public sealed class PreferencesStore(string? directory = null)
{
    private readonly string _path = Path.Combine(
        directory ?? AppData.Root,
        "prefs.json");

    public Preferences Load()
    {
        try
        {
            return File.Exists(_path) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(_path), CoralApi.Json) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] couldn't read preferences: {e.Message}");
            return new();
        }
    }

    public void Save(Preferences prefs)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, JsonSerializer.Serialize(prefs, CoralApi.Json));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Console.Error.WriteLine($"[Coral] couldn't save preferences: {e.Message}");
        }
    }
}
