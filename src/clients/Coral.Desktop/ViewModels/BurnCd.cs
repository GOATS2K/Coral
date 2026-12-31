using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Services.Cd;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>A track in the Burn to CD window. Ticked, it goes on the CD.</summary>
/// <param name="problem">Why it can't go on a CD.</param>
public sealed partial class BurnRow(SimpleTrackDto track, string? problem, Action changed) : ObservableObject
{
    public SimpleTrackDto Track { get; } = track;
    public bool CanGo { get; } = problem is null;
    public string Title => Track.Title;
    public string Artist { get; } = problem ?? track.ArtistLine();
    public string Duration { get; } = ModelExtensions.Time(track.DurationInSeconds);
    [ObservableProperty] private bool _goes;
    /// <summary>Its number on the CD.</summary>
    [ObservableProperty] private string _number = "";

    partial void OnGoesChanged(bool value) => changed();
}

public enum BurnStep { Settings, Preparing, Burning, Checking, Done, Failed }

/// <summary>
/// Burn to CD: the tracks and how full the CD gets, its names, the burner and its settings. Burn shows the same window
/// smaller, with the disc turning until the CD is done.
/// </summary>
public sealed partial class BurnCdDialog : ObservableObject
{
    private const int MaxTracks = 99;
    private const int PauseSeconds = 2;
    /// <summary>Seconds on an 80 minute CD-R.</summary>
    private const int Capacity = CdAudio.Capacity / CdAudio.SectorsPerSecond;
    private const string VariousArtists = "Various Artists";
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(2);

    private readonly ICoralApi _api;
    private readonly ICdBurner _burner;
    private readonly TimeProvider _time;
    private readonly CancellationTokenSource _closed = new();
    /// <summary>The artist follows the tracks until the user types one, or when the album has its own.</summary>
    private bool _artistIsSet;
    private bool _arranging;
    private string? _driveId;
    private int? _speed;
    private long _began;

    /// <param name="artist">The album's. Null for a playlist: from its tracks.</param>
    internal BurnCdDialog(ICoralApi api, ICdBurner burner, string album, string? artist, IReadOnlyList<SimpleTrackDto> tracks, TimeProvider? time = null)
    {
        (_api, _burner, _album, _artist, _time) = (api, burner, album, artist ?? "", time ?? TimeProvider.System);
        _artistIsSet = artist is not null;
        Rows = tracks.Select(t => new BurnRow(t, t.Format.SampleRate is { } rate and not 44100 ? $"{rate / 1000.0:0.#} kHz can’t go on a CD yet" : null, Count)).ToList();
        TickWhatFits();
        Watch().Forget();
    }

    // MARK: What goes on the CD

    [ObservableProperty] private string _album;
    [ObservableProperty] private string _artist;
    public IReadOnlyList<BurnRow> Rows { get; }
    /// <summary>How full the CD is, 0...1.</summary>
    [ObservableProperty] private double _filled;
    [ObservableProperty] private string _length = "";
    [ObservableProperty] private string _room = "";
    [ObservableProperty] private bool _isTooLong;
    /// <summary>Whether something is ticked: the link above the list unticks all, or ticks what fits.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(TickLabel))] private bool _hasTicks;
    public string TickLabel => HasTicks ? "Untick all" : "Tick what fits";
    [ObservableProperty] private string _chosen = "";
    private bool _ticking;

    partial void OnArtistChanged(string value) => _artistIsSet |= !_arranging;

    /// <summary>From the top, as long as there is room.</summary>
    private void TickWhatFits()
    {
        var fits = new HashSet<BurnRow>();
        var seconds = 0;
        foreach (var row in Rows.Where(r => r.CanGo).Take(MaxTracks))
        {
            seconds = End(seconds, fits.Count, row);
            // No later, shorter one takes its place: the playlist's order stays whole
            if (seconds > Capacity) break;
            fits.Add(row);
        }
        Tick(fits.Contains);
    }

    private void Tick(Func<BurnRow, bool> goes)
    {
        _ticking = true;
        foreach (var row in Rows) row.Goes = goes(row);
        _ticking = false;
        Count();
    }

    [RelayCommand]
    private void ToggleTicks()
    {
        if (HasTicks) Tick(_ => false);
        else TickWhatFits();
    }

    private int End(int seconds, int count, BurnRow row) => seconds + row.Track.DurationInSeconds + (HasPauses && count > 0 ? PauseSeconds : 0);

    /// <summary>What the ticked tracks come to.</summary>
    private void Count()
    {
        if (_ticking) return;
        var (seconds, count) = (0, 0);
        foreach (var row in Rows)
        {
            if (row.Goes) (seconds, count) = (End(seconds, count, row), count + 1);
            row.Number = row.Goes ? $"{count}" : "";
        }
        HasTicks = count > 0;
        Chosen = $"{count} of {ModelExtensions.Count(Rows.Count, "track")}";
        Filled = Math.Min(1, (double)seconds / Capacity);
        Length = $"{Minutes(seconds)} of {Minutes(Capacity)}";
        IsTooLong = seconds > Capacity || count > MaxTracks;
        Room = seconds > Capacity ? $"{Minutes(seconds - Capacity)} too long" : count > MaxTracks ? $"A CD holds {MaxTracks} tracks" : $"{Minutes(Capacity - seconds)} free";
        if (!_artistIsSet)
        {
            _arranging = true;
            Artist = ArtistOf(Rows.Where(r => r.Goes).Select(r => r.Track));
            _arranging = false;
        }
        BurnCommand.NotifyCanExecuteChanged();
    }

    /// <summary>As for an album: up to three artists by name, more are Various Artists.</summary>
    internal static string ArtistOf(IEnumerable<SimpleTrackDto> tracks)
    {
        var artists = tracks.SelectMany(t => t.Artists.Where(a => a.Role == ArtistRole.Main)).Select(a => a.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return artists.Count > 3 ? VariousArtists : ModelExtensions.ArtistLine(artists);
    }

    /// <summary>A CD's length is in minutes, also past the hour.</summary>
    private static string Minutes(int seconds) => $"{seconds / 60}:{seconds % 60:00}";

    // MARK: The burner

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Drive), nameof(DriveName), nameof(DiscText), nameof(SpeedText), nameof(HasSpeeds), nameof(IsReady), nameof(HasChoice))]
    [NotifyCanExecuteChangedFor(nameof(BurnCommand))] private IReadOnlyList<CdDrive>? _drives;

    private CdDrive? Drive => Drives?.FirstOrDefault(d => d.Id == _driveId) ?? Drives?.FirstOrDefault();
    /// <summary>Null while Coral looks for the first time.</summary>
    public string DriveName => Drives is null ? "Looking…" : Drive?.Name ?? "Connect a CD burner";
    public bool HasChoice => Drives is { Count: > 1 };
    public bool IsReady => Drive?.Disc == CdDisc.Blank;
    public string DiscText => Drive?.Disc switch
    {
        CdDisc.Blank => "Blank CD-R",
        CdDisc.NotBlank => "Not blank",
        CdDisc.None => "Insert a blank CD",
        _ => "–",
    };

    /// <summary>The slowest one, until the user picks: such CDs play in more players.</summary>
    private int? Speed => Drive is { Speeds: { Count: > 0 } speeds } ? _speed is { } picked && speeds.Contains(picked) ? picked : speeds[0] : null;
    public bool HasSpeeds => Speed is not null;
    public string SpeedText => Speed is { } speed ? Times(speed) : "–";
    /// <summary>For the turning disc.</summary>
    public double Turning => (Speed ?? CdAudio.SectorsPerSecond * 10) / (double)CdAudio.SectorsPerSecond;
    private static string Times(int speed) => $"{speed / (double)CdAudio.SectorsPerSecond:0}x";

    public IReadOnlyList<MenuEntry> SpeedMenu() => (Drive?.Speeds ?? []).Select(s => new MenuEntry(Times(s), null, () =>
    {
        _speed = s;
        OnPropertyChanged(nameof(SpeedText));
    }) { Checked = s == Speed }).ToList();

    public IReadOnlyList<MenuEntry> DriveMenu() => (Drives ?? []).Select(d => new MenuEntry(d.Name, null, () =>
    {
        _driveId = d.Id;
        OnPropertyChanged(string.Empty);
        BurnCommand.NotifyCanExecuteChanged();
    }) { Checked = d == Drive }).ToList();

    [ObservableProperty] private bool _hasTitles = true;
    [ObservableProperty] private bool _hasPauses;
    [ObservableProperty] private bool _checks = true;
    [ObservableProperty] private bool _ejects = true;

    partial void OnHasPausesChanged(bool value) => Count();

    /// <summary>Looks at the burners until the window closes, so a new disc shows by itself.</summary>
    private async Task Watch()
    {
        while (!_closed.IsCancellationRequested)
        {
            if (InSettings && await Task.Run(_burner.Look) is var now && (Drives is null || !Same(now, Drives))) Drives = now;
            await Task.Delay(LookEvery, _time, _closed.Token);
        }

        static bool Same(IReadOnlyList<CdDrive> a, IReadOnlyList<CdDrive> b) =>
            a.Count == b.Count && a.Zip(b).All(p => p.First with { Speeds = p.Second.Speeds } == p.Second && p.First.Speeds.SequenceEqual(p.Second.Speeds));
    }

    // MARK: The burn

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InSettings), nameof(Turns), nameof(Turning), nameof(Writes), nameof(Stays), nameof(CanCancel), nameof(IsDone), nameof(HasFailed), nameof(Headline), nameof(Detail), nameof(ShowsBar))]
    [NotifyCanExecuteChangedFor(nameof(BurnCommand))] private BurnStep _step;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Detail), nameof(Percent))] private double _progress;
    /// <summary>How much of the disc is written, for the picture.</summary>
    [ObservableProperty] private double _written;
    [ObservableProperty] private string _nowBurning = "";
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Detail))] private string? _error;

    public bool InSettings => Step == BurnStep.Settings;
    public bool Turns => Step is BurnStep.Burning or BurnStep.Checking && !Motion.Reduced;
    public bool Writes => Step == BurnStep.Burning;
    /// <summary>Closing the window now would lose the CD.</summary>
    public bool Stays => Step is BurnStep.Burning or BurnStep.Checking;
    public bool CanCancel => Step == BurnStep.Preparing;
    public bool IsDone => Step == BurnStep.Done;
    public bool HasFailed => Step == BurnStep.Failed;
    public bool ShowsBar => Step is BurnStep.Preparing or BurnStep.Burning or BurnStep.Checking;
    public string Percent => $"{Progress:0%}";

    public string Headline => Step switch
    {
        BurnStep.Preparing => "Getting the music",
        BurnStep.Burning => "Burning",
        BurnStep.Checking => "Checking the CD",
        BurnStep.Done => "Your CD is ready",
        _ => "The CD didn’t work out",
    };

    public string Detail => Step switch
    {
        BurnStep.Burning when Left() is { } minutes => minutes <= 1 ? "About a minute left" : $"About {minutes} minutes left",
        BurnStep.Failed => Error ?? "",
        _ => "",
    };

    /// <summary>Null in the first moments, while the burner fills its own memory: it would be a guess.</summary>
    private int? Left() => Progress < 0.02 ? null : (int)Math.Ceiling(_time.GetElapsedTime(_began).TotalMinutes * (1 - Progress) / Progress);

    private bool CanBurn => InSettings && IsReady && HasTicks && !IsTooLong;

    [RelayCommand(CanExecute = nameof(CanBurn))]
    private async Task Burn()
    {
        if (Drive is not { } drive || Speed is not { } speed) return;
        var going = Rows.Where(r => r.Goes).ToList();
        var job = new CdJob(_api, drive, speed, new CdName(Album.Trim(), Artist.Trim()), going.Select(r => new CdTrack(r.Track.Id, new CdName(r.Track.Title, r.Track.ArtistLine()))).ToList(),
            HasTitles, HasPauses ? PauseSeconds : 0, Checks, Ejects);
        (Error, Progress, Written, NowBurning) = (null, 0, 0, "");
        Step = BurnStep.Preparing;
        var worked = await Guard.Run(() => CdBurn.Run(job, _burner, p => Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(p, going)), _closed.Token), "burn a CD",
            e => Error = e is CoralApiException ? Guard.DialogText(e) : e is IOException ? e.Message : Guard.Unexpected);
        if (!_closed.IsCancellationRequested) Step = worked ? BurnStep.Done : BurnStep.Failed;
    }

    private void Show(CdProgress p, IReadOnlyList<BurnRow> going)
    {
        // The last ones can come after the end
        if (!ShowsBar) return;
        if (p.Step == CdStep.Burning && Step != BurnStep.Burning) _began = _time.GetTimestamp();
        Progress = p.Done;
        Step = p.Step switch { CdStep.Preparing => BurnStep.Preparing, CdStep.Burning => BurnStep.Burning, _ => BurnStep.Checking };
        if (p.Step == CdStep.Preparing) return;
        Written = p.Step == CdStep.Burning ? p.Done * Filled : Filled;
        NowBurning = p.Step == CdStep.Burning ? TrackAt(p.Done, going) : "";
    }

    private static string TrackAt(double done, IReadOnlyList<BurnRow> going)
    {
        var at = done * going.Sum(r => r.Track.DurationInSeconds);
        var index = 0;
        while (index < going.Count - 1 && at >= going[index].Track.DurationInSeconds) at -= going[index++].Track.DurationInSeconds;
        return $"{index + 1} of {going.Count} · {going[index].Title}";
    }

    /// <summary>After a failure: the settings are as they were.</summary>
    [RelayCommand] private void Back() => Step = BurnStep.Settings;

    public void Close() => _closed.Cancel();
}

public sealed partial class ShellViewModel
{
    /// <summary>Burn to CD…: only Windows' burning is built so far.</summary>
    /// <param name="artist">The album's, or null for a playlist.</param>
    private MenuEntry? BurnEntry(string name, string? artist, Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks) => !OperatingSystem.IsWindows() ? null
        : new("Burn to CD…", Icons.Disc, () => OpenBurn(name, artist, tracks, new WindowsCdBurner()).Forget()) { Greyed = Offline };

#if DEBUG
    private MenuEntry PretendBurnEntry(string name, string? artist, Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks) =>
        new("Pretend to burn…", Icons.Disc, () => OpenBurn(name, artist, tracks, new PretendBurner()).Forget());
#endif

    private Task OpenBurn(string name, string? artist, Func<Task<IReadOnlyList<SimpleTrackDto>>> load, ICdBurner burner) => Guarded(async () =>
    {
        if (Offline || Api is not { } api || !OperatingSystem.IsWindows()) return;
        var tracks = await load();
        if (Api == api && tracks.Count > 0) Modal = new BurnCdDialog(api, burner, name, artist, tracks);
    });
}
