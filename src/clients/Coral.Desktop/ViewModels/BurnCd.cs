using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Services.Cd;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>A track on the Burn to CD page, in the list or found by the search. Ticked, it goes on the CD.</summary>
public sealed partial class BurnRow(SimpleTrackDto track, Uri? cover, Action<BurnRow> changed) : ObservableObject
{
    public SimpleTrackDto Track { get; } = track;
    public Uri? Cover { get; } = cover;
    public bool CanGo => Track.Format.SampleRate == 44100;
    public string Title => Track.Title;
    public string Artist => CanGo ? Track.ArtistLine() : $"{Track.Format.SampleRate / 1000.0:0.#} kHz can’t go on a CD yet";
    public string Duration { get; } = ModelExtensions.Time(track.DurationInSeconds);
    [ObservableProperty] private bool _goes;
    /// <summary>Its number on the CD.</summary>
    [ObservableProperty] private string _number = "";

    partial void OnGoesChanged(bool value) => changed(this);
}

public enum BurnStep { Settings, Preparing, Burning, Checking, Done, Failed }

/// <summary>
/// A CD to burn: its tracks and how full it gets, its names, the burner and its settings (<see cref="BurnCdPageViewModel"/>
/// shows them), then the burn, in a window over the page with the disc turning until the CD is done.
/// </summary>
public sealed partial class BurnCd : ObservableObject
{
    private const int MaxTracks = 99;
    private const int PauseSeconds = 2;
    /// <summary>Seconds on the disc in the burner; without a blank one, on an 80 minute CD-R.</summary>
    private int Capacity => (Drive?.Sectors ?? CdAudio.Capacity) / CdAudio.SectorsPerSecond;
    private const string VariousArtists = "Various Artists";
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(2);

    private readonly ICoralApi _api;
    private readonly ICdBurner _burner;
    private readonly TimeProvider _time;
    private readonly Func<SimpleTrackDto, Uri?> _cover;
    private CancellationTokenSource _burning = new();
    /// <summary>The artist follows the tracks until the user types one, or when the album has its own.</summary>
    private bool _artistIsSet;
    private bool _arranging;
    private string? _driveId;
    private int? _speed;
    /// <summary>When the burn, or the check, was a little under way. Before that the drive warms up, and its speed says nothing.</summary>
    private UnderWay? _underWay;
    /// <summary>The burn itself went through: only the check can have failed.</summary>
    private bool _isBurned;
    private sealed record UnderWay(long At, double Done);

    /// <param name="artist">The album's. Null for a playlist: from its tracks.</param>
    internal BurnCd(ICoralApi api, ICdBurner burner, string album, string? artist, IReadOnlyList<SimpleTrackDto> tracks, Func<SimpleTrackDto, Uri?> cover, TimeProvider? time = null)
    {
        (_api, _burner, _album, _artist, _cover, _time) = (api, burner, album, artist ?? "", cover, time ?? TimeProvider.System);
        _artistIsSet = artist is not null;
        Rows = new(tracks.Select(Row));
        TickWhatFits();
    }

    // MARK: What goes on the CD

    [ObservableProperty] private string _album;
    [ObservableProperty] private string _artist;
    public ObservableCollection<BurnRow> Rows { get; }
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

    private BurnRow Row(SimpleTrackDto track) => new(track, _cover(track), Changed);

    /// <summary>The track's row in the list. One that isn't there gets a new row, which joins the end of the list once it is ticked.</summary>
    internal BurnRow RowOf(SimpleTrackDto track) => Rows.FirstOrDefault(r => r.Track.Id == track.Id) ?? Row(track);

    private void Changed(BurnRow row)
    {
        if (_ticking) return;
        if (!Rows.Contains(row)) Rows.Add(row);
        Count();
    }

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
    private static string Times(int speed) => $"{speed / (double)CdAudio.SectorsPerSecond:0}x";

    public IReadOnlyList<MenuEntry> SpeedMenu() => (Drive?.Speeds ?? []).Select(s => new MenuEntry(Times(s), null, () =>
    {
        _speed = s;
        OnPropertyChanged(nameof(SpeedText));
    }) { Checked = s == Speed }).ToList();

    /// <summary>Another disc can be shorter. The ticks stay: the page says what is too long.</summary>
    partial void OnDrivesChanged(IReadOnlyList<CdDrive>? value) => Count();

    public IReadOnlyList<MenuEntry> DriveMenu() => (Drives ?? []).Select(d => new MenuEntry(d.Name, null, () =>
    {
        _driveId = d.Id;
        OnPropertyChanged(string.Empty);
        Count();
    }) { Checked = d == Drive }).ToList();

    [ObservableProperty] private bool _hasTitles = true;
    [ObservableProperty] private bool _hasPauses;
    [ObservableProperty] private bool _checks = true;
    [ObservableProperty] private bool _ejects = true;

    partial void OnHasPausesChanged(bool value) => Count();

    /// <summary>Looks at the burners while the page shows, so a new disc shows by itself.</summary>
    internal async Task Watch(CancellationToken left)
    {
        while (!left.IsCancellationRequested)
        {
            if (InSettings && await Task.Run(_burner.Look, left) is var now && (Drives is null || !Same(now, Drives))) Drives = now;
            await Task.Delay(LookEvery, _time, left);
        }

        static bool Same(IReadOnlyList<CdDrive> a, IReadOnlyList<CdDrive> b) =>
            a.Count == b.Count && a.Zip(b).All(p => p.First with { Speeds = p.Second.Speeds } == p.Second && p.First.Speeds.SequenceEqual(p.Second.Speeds));
    }

    // MARK: The burn

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InSettings), nameof(Turns), nameof(Writes), nameof(Stays), nameof(CanCancel), nameof(IsDone), nameof(HasFailed), nameof(Headline), nameof(Detail), nameof(ShowsBar))]
    [NotifyCanExecuteChangedFor(nameof(BurnCommand))] private BurnStep _step;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Detail), nameof(Percent))] private double _progress;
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
        BurnStep.Preparing => "Getting the music…",
        BurnStep.Burning => "Burning…",
        BurnStep.Checking => "Checking the CD…",
        BurnStep.Done => "Your CD is ready",
        _ => _isBurned ? "CD check failed" : "The CD didn’t work out",
    };

    public string Detail => Step switch
    {
        BurnStep.Burning or BurnStep.Checking when Left() is { } minutes => minutes <= 1 ? "About a minute left" : $"About {minutes} minutes left",
        BurnStep.Failed => Error ?? "",
        _ => Album,
    };

    /// <summary>From the speed since it got under way. Null in the first moments: it would be a guess.</summary>
    private int? Left() => _underWay is { } from && Progress - from.Done >= 0.02 ? (int)Math.Ceiling(_time.GetElapsedTime(from.At).TotalMinutes * (1 - Progress) / (Progress - from.Done)) : null;

    private bool CanBurn => InSettings && IsReady && HasTicks && !IsTooLong;

    [RelayCommand(CanExecute = nameof(CanBurn))]
    private async Task Burn()
    {
        if (Drive is not { } drive || Speed is not { } speed) return;
        var going = Rows.Where(r => r.Goes).ToList();
        var job = new CdJob(_api, drive, speed, new CdName(Album.Trim(), Artist.Trim()), going.Select(r => new CdTrack(r.Track.Id, new CdName(r.Track.Title, r.Track.ArtistLine()))).ToList(),
            HasTitles, HasPauses ? PauseSeconds : 0, Checks, Ejects);
        (Error, Progress, NowBurning, _underWay) = (null, 0, "", null);
        Step = BurnStep.Preparing;
        var stop = (_burning = new CancellationTokenSource()).Token;
        var worked = await Guard.Run(() => CdBurn.Run(job, _burner, p => Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(p, going)), stop), "burn a CD",
            e => Error = e is CoralApiException ? Guard.DialogText(e) : e is IOException ? e.Message : Guard.Unexpected);
        _isBurned = Step == BurnStep.Checking;
        if (!stop.IsCancellationRequested) Step = worked ? BurnStep.Done : BurnStep.Failed;
    }

    private void Show(CdProgress p, IReadOnlyList<BurnRow> going)
    {
        // The last ones can come after the end
        if (!ShowsBar) return;
        var step = p.Step switch { CdStep.Preparing => BurnStep.Preparing, CdStep.Burning => BurnStep.Burning, _ => BurnStep.Checking };
        if (step != Step) _underWay = null;
        if (p.Done >= 0.02) _underWay ??= new UnderWay(_time.GetTimestamp(), p.Done);
        Progress = p.Done;
        Step = step;
        if (p.Step == CdStep.Preparing) return;
        NowBurning = p.Step == CdStep.Burning ? TrackAt(p.Done, going) : "";
    }

    private static string TrackAt(double done, IReadOnlyList<BurnRow> going)
    {
        // The burn begins with the table of contents and the titles, and ends with silence
        var at = done * (CdImage.SecondsBefore + going.Sum(r => r.Track.DurationInSeconds) + CdImage.SecondsAfter) - CdImage.SecondsBefore;
        var index = 0;
        while (index < going.Count - 1 && at >= going[index].Track.DurationInSeconds) at -= going[index++].Track.DurationInSeconds;
        return $"{index + 1} of {going.Count} · {going[index].Title}";
    }

    /// <summary>Cancel, Done, or Back after a failure: the page is as it was.</summary>
    public void Close()
    {
        _burning.Cancel();
        Step = BurnStep.Settings;
    }
}

/// <summary>Burn to CD: the CD's tracks with a search to add more, and at the right its names, how full it is, and the burner.</summary>
public sealed partial class BurnCdPageViewModel : PageViewModel
{
    private const int MaxMatches = 8;
    private static readonly TimeSpan Debounce = TimeSpan.FromMilliseconds(250);
    private CancellationTokenSource _search = new();

    internal BurnCdPageViewModel(ShellViewModel shell, BurnCd cd) : base(shell)
    {
        Cd = cd;
        cd.PropertyChanged += OnCdChanged;
    }

    public BurnCd Cd { get; }
    public override string Heading => "Burn to CD";
    public override bool HasWash => false;

    protected override Task Load() => Task.CompletedTask;

    /// <summary>The burn has its own window over the page.</summary>
    private void OnCdChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(BurnCd.Step)) return;
        if (!Cd.InSettings) Shell.Modal = Cd;
        else if (Shell.Modal == Cd) Shell.Modal = null;
    }

    // MARK: Adding tracks

    [ObservableProperty] private string _query = "";
    [ObservableProperty] private IReadOnlyList<BurnRow> _matches = [];
    /// <summary>Nothing found, or why the search failed.</summary>
    [ObservableProperty] private string? _searchNote;

    partial void OnQueryChanged(string value) => Search(value.Trim()).Forget();

    private async Task Search(string query)
    {
        _search.Cancel();
        var newer = (_search = new CancellationTokenSource()).Token;
        if (query.Length == 0)
        {
            (Matches, SearchNote) = ([], null);
            return;
        }
        try
        {
            await Task.Delay(Debounce, newer);
            var found = await Api.Search(query, SearchType.Tracks, MaxMatches, newer);
            if (newer.IsCancellationRequested) return;
            Matches = found.Tracks.Select(t => Cd.RowOf(t.Simple())).ToList();
            SearchNote = Matches.Count == 0 ? $"No results for “{query}”" : null;
        }
        catch (OperationCanceledException) when (newer.IsCancellationRequested)
        {
            // A newer search took its place
        }
        catch (CoralApiException e)
        {
            Guard.Log("search for tracks to burn", e);
            if (!newer.IsCancellationRequested) (Matches, SearchNote) = ([], e.Message);
        }
    }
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
        if (Api == api && tracks.Count > 0) Navigate(new BurnCdPageViewModel(this, new BurnCd(api, burner, name, artist, tracks, t => AlbumArt(t.Album.Id))));
    });
}
