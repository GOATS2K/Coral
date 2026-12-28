using System.Text.Json;
using System.Text.Json.Serialization;
using Coral.Desktop.Api;

namespace Coral.Desktop.Services;

public enum Appearance { System, Light, Dark }

/// <summary>Where the music comes from: the library on this computer, or a Coral server (null: not chosen yet).</summary>
public enum LibraryChoice { ThisComputer, Server }

/// <summary>How keys show on rows and in Track details: Camelot ("8A") or Traditional ("A minor").</summary>
public enum KeyNotation { Camelot, Traditional }

/// <summary>The time at the right end of the seek bar: what is left (-3:36) or the track's length (5:08).</summary>
public enum SeekBarTime { Remaining, Total }

[JsonConverter(typeof(JsonStringEnumConverter<RecentSearchKind>))]
public enum RecentSearchKind { Artist, Album, Track }

/// <summary>
/// One row of Recent searches: an artist, album or track opened from search (never the typed text). A track keeps
/// itself, so it plays and greys offline without the server; an album keeps itself, so its menu has its artists.
/// </summary>
public sealed record RecentSearch(RecentSearchKind Kind, Guid Id, string Title, string Subtitle, Guid? AlbumId = null, SimpleTrackDto? Track = null,
    SimpleAlbumDto? Album = null);

/// <summary>What the device keeps of Home's analysis card on a server: it appeared during this run, or it was closed.</summary>
public sealed record AnalysisNoticeState(bool Shown = false, bool Closed = false);

/// <summary>
/// What the app remembers apart from the session: the server address (kept after Sign out), the appearance and
/// the streaming quality (null bitrate: Original), New downloads and the download folder (null: ~/Music/Coral), and
/// each screen's sort order (it used to reset on every visit), Settings › Key and BPM (both columns off, Camelot), and
/// Recent searches, keyed per server and user (<see cref="ViewModels.RecentSearches.Key"/>), and the zoom. For the library on this
/// computer: this device's id and the owner's name (no tokens: the owner signs in again with each connection).
/// </summary>
public sealed record Preferences(string? Server = null, Appearance Appearance = Appearance.System, int? Bitrate = null,
    DownloadQuality NewDownloads = DownloadQuality.Ask, string? DownloadLocation = null,
    IReadOnlyList<string>? DownloadedOnly = null, IReadOnlyDictionary<string, string>? Sorts = null, double? Volume = null,
    bool ShowKey = false, bool ShowBpm = false, KeyNotation KeyNotation = KeyNotation.Camelot, SeekBarTime SeekBarTime = SeekBarTime.Remaining,
    IReadOnlyDictionary<string, IReadOnlyList<RecentSearch>>? RecentSearches = null, LibraryChoice? Library = null,
    Guid? ThisComputerDevice = null, string? ThisComputerOwner = null,
    // Settings › Updates: when Coral last checked, and the standalone server's version it last read (for the check
    // while offline).
    DateTimeOffset? UpdateChecked = null, string? LastServerVersion = null,
    // Where the main window was when it closed (null: the default size, centred).
    WindowPlace? Window = null,
    // Home's card for the first sound analysis, per server (ShellViewModel.Hash of the server address).
    IReadOnlyDictionary<string, AnalysisNoticeState>? AnalysisNotices = null,
    // The zoom the user chose with Ctrl + and Ctrl − (null: 100 %); a smaller screen may show less.
    double? Zoom = null,
    // The sidebar's width (76: the narrow one) and Up next's, as the user dragged them (null: the normal width).
    [property: JsonConverter(typeof(WidthConverter))] double? SidebarWidth = null,
    [property: JsonConverter(typeof(WidthConverter))] double? UpNextWidth = null,
    // Convert's presets, the last used first (null: the ones Coral starts with).
    IReadOnlyList<ConvertPreset>? ConvertPresets = null,
    // The artist page's view: the grid of covers (false: the list, every release with its tracks).
    bool ArtistGrid = false);

/// <summary>prefs.json next to session.json; unlike the session it survives Sign out.</summary>
public sealed class PreferencesStore(string? directory = null)
{
    private readonly string _path = Path.Combine(
        directory ?? AppData.Root,
        "prefs.json");

    /// <summary>The file is there but can't be opened. Saving would put the defaults over the user's settings.</summary>
    private bool _unreadable;

    /// <summary>The settings couldn't be read, so the app started with the default ones.</summary>
    public bool Failed { get; private set; }

    public Preferences Load()
    {
        try
        {
            _unreadable = false;
            return File.Exists(_path) ? JsonSerializer.Deserialize<Preferences>(File.ReadAllText(_path), CoralApi.Json) ?? new() : new();
        }
        catch (Exception e) when (e is IOException or JsonException or NotSupportedException or UnauthorizedAccessException)
        {
            Guard.Log("couldn't read the settings", e);
            Failed = true;
            _unreadable = e is IOException or UnauthorizedAccessException || !KeepDamaged();
            return new();
        }
    }

    /// <summary>Moves the damaged file to prefs.broken.json, before a save writes over it.</summary>
    private bool KeepDamaged()
    {
        var kept = Path.ChangeExtension(_path, ".broken.json");
        try
        {
            File.Move(_path, kept, overwrite: true);
            Console.Error.WriteLine($"[Coral] the damaged settings are kept in {kept}");
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Guard.Log("couldn't keep the damaged settings", e);
            return false;
        }
    }

    public void Save(Preferences prefs)
    {
        if (_unreadable) return;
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
