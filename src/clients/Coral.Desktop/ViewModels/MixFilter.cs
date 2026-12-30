using System.Globalization;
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

    private int _startVersion;

    /// <summary>The panel opens with an empty field and the playing track.</summary>
    public void OpenStart()
    {
        StartFind = "";
        FindStarts("").Forget();
    }

    partial void OnStartFindChanged(string value) => FindStarts(value.Trim()).Forget();

    /// <summary>Asks the server once typing stops for 200 ms.</summary>
    private async Task FindStarts(string text)
    {
        var version = ++_startVersion;
        NoStarts = false;
        if (text.Length == 0)
        {
            Starts = _shell.Player.Current is { Track: var playing } ? [Start(playing)] : [];
            ShowsPlaying = Starts.Count > 0;
            return;
        }
        await Task.Delay(200);
        if (version != _startVersion || _shell.Api is not { } api) return;
        try
        {
            var found = await api.TrackPage(TrackSort.Title, text, 0, 30);
            if (version != _startVersion) return;
            Starts = found.Tracks.Select(Start).ToList();
            ShowsPlaying = false;
            NoStarts = Starts.Count == 0;
        }
        catch (CoralApiException e)
        {
            _shell.Failed(e);
        }
    }

    private MixStart Start(SimpleTrackDto t) =>
        new(t, _shell.AlbumArt(t.Album.Id), Facts(t), new RelayCommand(() => Show(TrackMix.StartingFrom(t))));

    // MARK: Key

    private string? Picked => HasSeed ? null : Mix.Keys.FirstOrDefault();
    public bool HasKey => Picked is not null;
    public string KeyLabel => Picked is not { } k ? "Key" : Mix.Keys.Count > 1 ? $"{Name(k)} and keys that mix" : Name(k);

    /// <summary>The panel lists the major keys, else the minor ones.</summary>
    [ObservableProperty] private bool _major;
    [ObservableProperty] private bool _withMixing;
    public IReadOnlyList<MixChoice> Keys { get; private set; } = [];

    /// <summary>The panel opens on the side of the picked key.</summary>
    public void OpenKey() => Major = Picked?.EndsWith('B') ?? Major;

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

    private int _bpmVersion;

    /// <summary>The panel opens with the filter's range. Filling the fields changes no filter.</summary>
    public void OpenBpm()
    {
        FromText = $"{Mix.From}";
        ToText = $"{Mix.To}";
        _bpmVersion++;
    }

    partial void OnFromTextChanged(string value) => TakeBpm().Forget();
    partial void OnToTextChanged(string value) => TakeBpm().Forget();

    /// <summary>The range counts once typing stops for 400 ms: "1" on the way to "174" is no range.</summary>
    private async Task TakeBpm()
    {
        var version = ++_bpmVersion;
        await Task.Delay(400);
        if (version != _bpmVersion || HasSeed) return;
        Show(Mix with { From = Number(FromText), To = Number(ToText) });
    }

    private static double? Number(string text) =>
        double.TryParse(text.Trim().Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    [RelayCommand]
    private void AnyBpm()
    {
        FromText = ToText = "";
        _bpmVersion++;
        Show(Mix with { From = null, To = null });
    }
}
