using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>A Key notation menu item: the notation and its example ("8A", "A minor").</summary>
public sealed record NotationOption(KeyNotation Notation, string Example);

/// <summary>
/// Settings › Key and BPM: the Key and BPM columns on track rows (both off by default) and the key notation. One
/// object on the shell, so every row on screen binds to it and changes at once.
/// </summary>
public sealed partial class TrackColumns : ObservableObject
{
    public TrackColumns(bool showKey = false, bool showBpm = false, KeyNotation notation = KeyNotation.Camelot)
    {
        _showKey = showKey;
        _showBpm = showBpm;
        _notation = notation;
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Any))] private bool _showKey;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Any))] private bool _showBpm;

    /// <summary>Rows keep no space for the cells while both are off.</summary>
    public bool Any => ShowKey || ShowBpm;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(KeyWidth), nameof(NotationName))] private KeyNotation _notation;

    /// <summary>The key column: 48 wide for Camelot ("8A"), 80 for Traditional ("A minor").</summary>
    public double KeyWidth => Notation == KeyNotation.Camelot ? 48 : 80;

    /// <summary>The Key notation row's value.</summary>
    public string NotationName => MusicalKey.NotationName(Notation);
}

/// <summary>A track's key, BPM and mood as Coral shows them. The same text as Coral.Web (src/lib/musicalKey.ts).</summary>
public static class MusicalKey
{
    public static readonly IReadOnlyList<NotationOption> Notations = [new(KeyNotation.Camelot, "8A"), new(KeyNotation.Traditional, "A minor")];

    public static string NotationName(KeyNotation n) => n == KeyNotation.Camelot ? "Camelot" : "Traditional";

    private static string Name(SimpleTrackDto t, KeyNotation n) => t.Key is not { } k ? "" : n == KeyNotation.Camelot ? k.Camelot : k.Name;

    private static bool KeyEstimated(SimpleTrackDto t) => t.Key?.Source == MusicalKeySource.Estimated;

    /// <summary>The row's key cell: "8A" or "A minor", "≈ 8A" for an estimate, empty with no key.</summary>
    public static string KeyText(SimpleTrackDto t, KeyNotation n) => Name(t, n) is { Length: > 0 } s && KeyEstimated(t) ? $"≈ {s}" : Name(t, n);

    /// <summary>The key cell's tooltip and the row's description: "Key 8A" or "Estimated key 8A"; null with no key.</summary>
    public static string? KeyLabel(SimpleTrackDto t, KeyNotation n) =>
        Name(t, n) is { Length: > 0 } s ? $"{(KeyEstimated(t) ? "Estimated key" : "Key")} {s}" : null;

    /// <summary>The BPM, rounded; null when unknown.</summary>
    public static int? Bpm(SimpleTrackDto t) => t.Bpm is > 0 and var b ? (int)Math.Round(b, MidpointRounding.AwayFromZero) : null;

    private static bool BpmEstimated(SimpleTrackDto t) => t.BpmSource == BpmSource.Estimated;

    /// <summary>The row's BPM cell: "174 BPM", or "≈ 174 BPM" for an estimate; empty when unknown.</summary>
    public static string BpmText(SimpleTrackDto t) => Bpm(t) is { } b ? BpmEstimated(t) ? $"≈ {b} BPM" : $"{b} BPM" : "";

    /// <summary>The row's description: "174 BPM" or "Estimated 174 BPM"; null when unknown.</summary>
    public static string? BpmLabel(SimpleTrackDto t) => Bpm(t) is { } b ? BpmEstimated(t) ? $"Estimated {b} BPM" : $"{b} BPM" : null;

    /// <summary>
    /// A track row's description for screen readers: the shown key and BPM, then the menu hint, as
    /// "Key 8A. 174 BPM. Actions: Shift+F10". A hidden or missing value is left out.
    /// </summary>
    /// <summary>A row's description: the shown key and BPM, the menu key, and on a playlist row the move keys.</summary>
    public static string RowDescription(SimpleTrackDto t, bool showKey, bool showBpm, KeyNotation n, bool movable = false) =>
        string.Join(". ", new[] { showKey ? KeyLabel(t, n) : null, showBpm ? BpmLabel(t) : null, "Actions: Shift+F10", movable ? "Move: Alt+Up or Alt+Down." : null }.OfType<string>());

    /// <summary>Valence or energy (about 1 to 9) as its place on that scale: 1 is 0 %, 9 is 100 %.</summary>
    public static int ScalePercent(double v) => (int)Math.Round(Math.Clamp((v - 1) / 8, 0, 1) * 100, MidpointRounding.AwayFromZero);
}

/// <summary>A Track details list row: a label and its value.</summary>
public sealed record DetailRow(string Label, string Value);

/// <summary>A Track details mood row: the label, a 120px meter and the percent.</summary>
public sealed record MoodRow(string Label, int Percent)
{
    public string Text => $"{Percent}%";
    public double FillWidth => 120 * Percent / 100.0;
}

/// <summary>
/// Track details, from a track's menu: the cover, title and artists; Key (the chosen notation first) and BPM, with
/// "Unknown" when missing; then Mood: Aggressive, Relaxed, Happy, Valence and Energy, each shown only when known; then
/// the file, as Coral.Web's lib/audioFormat.ts writes it.
/// </summary>
public sealed partial class TrackDetailsDialog(SimpleTrackDto track, Uri? cover, KeyNotation notation) : ObservableObject
{
    public SimpleTrackDto Track { get; } = track;
    public Uri? Cover { get; } = cover;
    public string Title => Track.Title;
    public string Artists => Track.ArtistLine();

    private bool KeyEstimated => Track.Key?.Source == MusicalKeySource.Estimated;
    private bool BpmEstimated => MusicalKey.Bpm(Track) is not null && Track.BpmSource == BpmSource.Estimated;

    public IReadOnlyList<DetailRow> Rows =>
    [
        new("Key", Track.Key is not { } k ? "Unknown"
            : (KeyEstimated ? "≈ " : "") + (notation == KeyNotation.Camelot ? $"{k.Camelot} · {k.Name}" : $"{k.Name} · {k.Camelot}")),
        new("BPM", MusicalKey.Bpm(Track) is not { } b ? "Unknown" : BpmEstimated ? $"≈ {b}" : $"{b}"),
    ];

    /// <summary>"≈ Estimated by Coral." under the list when the key or the BPM is an estimate.</summary>
    public bool HasEstimate => KeyEstimated || BpmEstimated;

    public IReadOnlyList<MoodRow> Mood
    {
        get
        {
            var rows = new List<MoodRow>();
            if (Track.Mood is { } m)
            {
                rows.Add(new("Aggressive", Pct(m.Aggressive)));
                rows.Add(new("Relaxed", Pct(m.Relaxed)));
                rows.Add(new("Happy", Pct(m.Happy)));
            }
            if (Track.Valence is { } v) rows.Add(new("Valence", MusicalKey.ScalePercent(v)));
            if (Track.Energy is { } e) rows.Add(new("Energy", MusicalKey.ScalePercent(e)));
            return rows;
        }
    }

    public bool HasMood => Mood.Count > 0;

    /// <summary>What the server tells of the file. Null until it answered, and when it can't.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(FileRows), nameof(FileNames), nameof(HasFile))] private TrackFileInfoDto? _file;

    /// <summary>The format, which comes with the track, and the size. A value Coral doesn't know (null or 0) has no row.</summary>
    public IReadOnlyList<DetailRow> FileRows
    {
        get
        {
            var rows = new List<DetailRow>();
            if (Track.Format is { } f)
            {
                if (f.Codec is { Length: > 0 } codec) rows.Add(new("Format", $"{CodecName(codec)} · {(DownloadFormat.IsLossless(Track) ? "Lossless" : "Lossy")}"));
                if (f.Bitrate > 0) rows.Add(new("Bitrate", $"{Number(f.Bitrate)} kbps"));
                if (f.SampleRate > 0) rows.Add(new("Sample rate", $"{Number(f.SampleRate / 1000.0)}kHz"));
                if (f.BitDepth is > 0) rows.Add(new("Bit depth", $"{f.BitDepth}-bit"));
                if (f.Channels is > 0 and var c) rows.Add(new("Channels", c switch { 1 => "Mono", 2 => "Stereo", _ => $"{c}" }));
            }
            if (File is { SizeInBytes: > 0 }) rows.Add(new("Size", GpuText.Bytes(File.SizeInBytes)));
            return rows;
        }
    }

    /// <summary>The long ones, with their text under the label.</summary>
    public IReadOnlyList<DetailRow> FileNames => File is null ? [] :
        new DetailRow[] { new("Audio MD5", File.AudioMd5 ?? ""), new("Filename", File.FileName), new("Folder", File.Folder ?? "") }.Where(r => r.Value.Length > 0).ToList();

    public bool HasFile => FileRows.Count + FileNames.Count > 0;

    private static string CodecName(string codec) => codec.ToLowerInvariant() switch
    {
        "opus" => "Opus", "vorbis" => "Vorbis", "wavpack" => "WavPack", "wmalossless" => "WMA", var other => other.ToUpperInvariant(),
    };

    private static string Number(double value) => value.ToString("#,0.###", CultureInfo.InvariantCulture);

    private static int Pct(double score) => (int)Math.Round(Math.Clamp(score, 0, 1) * 100, MidpointRounding.AwayFromZero);
}
