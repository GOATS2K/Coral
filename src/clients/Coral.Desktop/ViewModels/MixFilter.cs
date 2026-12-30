using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>What the Tracks page shows: tracks in these keys and this tempo. <paramref name="Seed"/> is the tune they should mix with.</summary>
public sealed record TrackMix(SimpleTrackDto? Seed, IReadOnlyList<string> Keys, double? From, double? To, int? Spread)
{
    public static readonly TrackMix None = new(null, [], null, null, null);
    public bool IsFiltered => Seed is not null || Keys.Count > 0 || From is not null || To is not null;

    /// <summary>The tracks that mix with this one: its key and the ones around it, and ±4 % of its tempo.</summary>
    public static TrackMix StartingFrom(SimpleTrackDto t) =>
        (None with { Seed = t, Keys = t.Key is { } k ? MusicalKey.Mixing(k.Camelot) : [] }).Within(t.Bpm > 0 ? 4 : null);

    /// <summary>The tempos a pitch fader reaches from the tune: ± this many percent.</summary>
    public TrackMix Within(int? spread) => this with
    {
        Spread = spread,
        From = spread is { } s ? Math.Round(Seed!.Bpm!.Value * (1 - s / 100.0), 1) : null,
        To = spread is { } p ? Math.Round(Seed!.Bpm!.Value * (1 + p / 100.0), 1) : null,
    };
}

/// <summary>A choice that is on or off: a chip on the card, or a row of the Key panel with the key's other name.</summary>
public sealed partial class MixChoice(string label, string? detail, Func<bool> on, Action pick) : ObservableObject
{
    public string Label { get; } = label;
    public string? Detail { get; } = detail;
    public bool On => on();
    [RelayCommand] private void Pick() => pick();
    public void Refresh() => OnPropertyChanged(nameof(On));
}

/// <summary>A track the list can start from.</summary>
public sealed record MixStart(SimpleTrackDto Track, Uri? Cover, string Facts, IRelayCommand Pick)
{
    public string Title => Track.Title;
    public string Artists => Track.ArtistLine();
}

/// <summary>The Tracks page's filters: the chips and their panels, and the card of the tune the list starts from.</summary>
public sealed partial class MixFilter : ObservableObject
{
    private static readonly int[] Percents = [2, 4, 6];
    private readonly ShellViewModel _shell;

    public MixFilter(ShellViewModel shell)
    {
        _shell = shell;
        shell.TrackInfo.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(TrackColumns.Notation)) return;
            MakeChips();
            Show(Mix);
        };
        ShowKeys();
    }

    public TrackMix Mix { get; private set; } = TrackMix.None;

    /// <summary>The chips stay while only their choice changes, so the keyboard's focus does too.</summary>
    public void Show(TrackMix mix)
    {
        var another = mix.Seed != Mix.Seed;
        Mix = mix;
        if (another) MakeChips();
        foreach (var choice in Wheel.Concat(Spreads).Concat(Keys)) choice.Refresh();
        OnPropertyChanged("");
    }

    private void MakeChips()
    {
        Wheel = Mix.Seed?.Key is not { } k ? [] :
            [.. MusicalKey.Wheel(k.Camelot).Select(s => new MixChoice(Name(s.Key), s.Step, () => Mix.Keys.Contains(s.Key), () => Toggle(s.Key))),
                new MixChoice("Any", null, () => Mix.Keys.Count == 0, () => Show(Mix with { Keys = [] }))];
        Spreads = Mix.Seed?.Bpm is not > 0 ? [] :
            [.. Percents.Select(p => new MixChoice($"±{p}%", null, () => Mix.Spread == p, () => Show(Mix.Within(p)))),
                new MixChoice("Any", null, () => Mix.Spread is null, () => Show(Mix.Within(null)))];
        ShowKeys();
    }

    private KeyNotation Notation => _shell.TrackInfo.Notation;
    private string Name(string camelot) => Notation == KeyNotation.Camelot ? camelot : MusicalKey.Traditional(camelot);

    // MARK: The card

    public bool HasSeed => Mix.Seed is not null;
    public string SeedTitle => Mix.Seed?.Title ?? "";
    public string SeedArtists => Mix.Seed?.ArtistLine() ?? "";
    public Uri? SeedCover => Mix.Seed is { } t ? _shell.AlbumArt(t.Album.Id) : null;
    public string SeedFacts => Mix.Seed is { } t ? Facts(t) : "";
    public string SeedLabel => $"Tracks that mix with {SeedTitle}";
    /// <summary>The keys that mix, in the order of the wheel, and Any.</summary>
    public IReadOnlyList<MixChoice> Wheel { get; private set; } = [];
    public IReadOnlyList<MixChoice> Spreads { get; private set; } = [];
    public string Range => HasSeed && Mix is { From: { } from, To: { } to } ? $"{from:0} to {to:0}" : "";

    private string Facts(SimpleTrackDto t) =>
        string.Join(" · ", new[] { MusicalKey.KeyText(t, Notation), MusicalKey.BpmText(t) }.Where(s => s.Length > 0));

    private void Toggle(string key) =>
        Show(Mix with { Keys = Mix.Keys.Contains(key) ? Mix.Keys.Where(k => k != key).ToList() : [.. Mix.Keys, key] });

    [RelayCommand] private void Clear() => Show(TrackMix.None);

    // MARK: Start from a track

    [ObservableProperty] private string _startFind = "";
    [ObservableProperty] private IReadOnlyList<MixStart> _starts = [];
    /// <summary>With no text the one row is the playing track.</summary>
    [ObservableProperty] private bool _showsPlaying;
    [ObservableProperty] private bool _noStarts;

    public MixStart Start(SimpleTrackDto t) =>
        new(t, _shell.AlbumArt(t.Album.Id), Facts(t), new RelayCommand(() => Show(TrackMix.StartingFrom(t))));

    // MARK: Key

    private string? Picked => HasSeed ? null : Mix.Keys.FirstOrDefault();
    public bool HasKey => Picked is not null;
    public string KeyLabel => Picked is not { } k ? "Key" : Mix.Keys.Count > 1 ? $"{Name(k)} and keys that mix" : Name(k);

    /// <summary>The panel lists the major keys, else the minor ones.</summary>
    [ObservableProperty] private bool _major;
    [ObservableProperty] private bool _withMixing;
    public IReadOnlyList<MixChoice> Keys { get; private set; } = [];

    [RelayCommand] private void ShowMinor() => Major = false;
    [RelayCommand] private void ShowMajor() => Major = true;
    partial void OnMajorChanged(bool value) => ShowKeys();
    partial void OnWithMixingChanged(bool value) => PickKey(Picked);

    private void ShowKeys()
    {
        Keys = [new MixChoice("Any key", null, () => !HasKey, () => PickKey(null)),
            .. MusicalKey.KeysOf(Major ? 'B' : 'A', Notation).Select(k => new MixChoice(Name(k),
                Notation == KeyNotation.Camelot ? MusicalKey.Traditional(k) : k, () => Picked == k, () => PickKey(k)))];
        OnPropertyChanged(nameof(Keys));
    }

    private void PickKey(string? key) =>
        Show(Mix with { Keys = key is null ? [] : WithMixing ? MusicalKey.Mixing(key) : [key] });

    // MARK: BPM

    public bool HasBpm => !HasSeed && (Mix.From ?? Mix.To) is not null;
    public string BpmLabel => HasSeed ? "" : Mix switch
    {
        { From: { } from, To: { } to } => $"{from} to {to} BPM",
        { From: { } from } => $"From {from} BPM",
        { To: { } to } => $"To {to} BPM",
        _ => "BPM",
    };
    [ObservableProperty] private string _fromText = "";
    [ObservableProperty] private string _toText = "";

    [RelayCommand]
    private void AnyBpm()
    {
        FromText = ToText = "";
        Show(Mix with { From = null, To = null });
    }
}
