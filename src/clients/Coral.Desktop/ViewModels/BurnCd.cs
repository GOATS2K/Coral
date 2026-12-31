using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Services.Cd;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>A track in the Burn to CD window.</summary>
/// <param name="fits">Whether the CD has room for it.</param>
/// <param name="problem">Why it can't go on a CD.</param>
public sealed partial class BurnRow(SimpleTrackDto track, int number, bool fits, string? problem, Action? remove) : ObservableObject
{
    public SimpleTrackDto Track { get; } = track;
    public bool Goes { get; } = fits && problem is null;
    public string Number { get; } = fits && problem is null ? $"{number}" : "–";
    public string Title => Track.Title;
    public string Artist { get; } = problem ?? track.ArtistLine();
    public string Duration { get; } = BurnCdDialog.Time(track.DurationInSeconds);
    /// <summary>It is being written now.</summary>
    [ObservableProperty] private bool _isBurning;
    public bool CanRemove => remove is not null;
    [RelayCommand] private void Remove() => remove?.Invoke();
}

public enum BurnStep { Choose, Preparing, Burning, Checking, Done, Failed }

/// <summary>
/// Burn to CD: the tracks as they will be on the disc, and the disc itself, which shows how full it gets and then fills
/// for real. Once the burn runs, the window stays until the CD is done.
/// </summary>
/// <param name="capacity">Seconds the CD holds.</param>
public sealed partial class BurnCdDialog : ObservableObject
{
    private const int MaxTracks = 99;
    private const int PauseSeconds = 2;
    private static readonly TimeSpan LookEvery = TimeSpan.FromSeconds(2);

    private readonly ICoralApi _api;
    private readonly ICdBurner _burner;
    private readonly TimeProvider _time;
    private readonly int _capacity;
    private readonly CancellationTokenSource _closed = new();
    private readonly List<SimpleTrackDto> _tracks;
    private long _began;

    internal BurnCdDialog(ICoralApi api, ICdBurner burner, string name, IReadOnlyList<SimpleTrackDto> tracks, TimeProvider? time = null, int capacity = CdAudio.Capacity / CdAudio.SectorsPerSecond)
    {
        (_api, _burner, _title, _tracks, _capacity, _time) = (api, burner, name, [.. tracks], capacity, time ?? TimeProvider.System);
        Arrange();
        Watch().Forget();
    }

    [ObservableProperty] private string _title;
    [ObservableProperty] private bool _hasPauses;
    [ObservableProperty] private IReadOnlyList<BurnRow> _rows = [];
    [ObservableProperty] private IReadOnlyList<double> _ends = [];
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Status))] [NotifyCanExecuteChangedFor(nameof(BurnCommand))] private CdDisc _disc = CdDisc.None;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Status), nameof(CanChange), nameof(Turns), nameof(Stays), nameof(IsOver), nameof(CloseLabel), nameof(HasFailed))]
    [NotifyCanExecuteChangedFor(nameof(BurnCommand))] private BurnStep _step;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Status))] private double _progress;
    /// <summary>The track that is being written: the list keeps it in view.</summary>
    [ObservableProperty] private BurnRow? _now;
    /// <summary>How much of the disc is written, for the picture.</summary>
    [ObservableProperty] private double _burned;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Status))] private string? _error;

    partial void OnHasPausesChanged(bool value) => Arrange();

    internal static string Time(int seconds) => seconds >= 6000 ? $"{seconds / 3600}:{seconds / 60 % 60:00}:{seconds % 60:00}" : $"{seconds / 60}:{seconds % 60:00}";

    public string Length { get; private set; } = "";
    public string? TooLong { get; private set; }

    /// <summary>In the playlist's order, as long as there is room. What doesn't fit stays in the list, greyed.</summary>
    private void Arrange()
    {
        var rows = new List<BurnRow>();
        var ends = new List<double>();
        var (at, left) = (0, 0);
        var full = false;
        foreach (var track in _tracks)
        {
            var problem = track.Format.SampleRate is { } rate and not 44100 ? $"{rate / 1000.0:0.#} kHz can’t go on a CD yet" : null;
            // One second more: the library's lengths are whole seconds
            var end = at + track.DurationInSeconds + (HasPauses && ends.Count > 0 ? PauseSeconds : 0);
            full |= problem is null && (end > _capacity || ends.Count == MaxTracks);
            if (problem is null && !full)
            {
                at = end;
                ends.Add((double)at / _capacity);
            }
            else if (problem is null) left++;
            rows.Add(new BurnRow(track, ends.Count, !full, problem, CanChange ? () => { _tracks.Remove(track); Arrange(); } : null));
        }
        (Rows, Ends) = (rows, ends);
        Length = $"{Time(at)} of {Time(_capacity)}";
        TooLong = left == 0 ? null : $"{ModelExtensions.Count(left, "track")} {(left == 1 ? "doesn’t" : "don’t")} fit.";
        OnPropertyChanged(nameof(Length));
        OnPropertyChanged(nameof(TooLong));
        BurnCommand.NotifyCanExecuteChanged();
    }

    public bool CanChange => Step is BurnStep.Choose or BurnStep.Failed;
    public bool Turns => Step is BurnStep.Burning or BurnStep.Checking && !Motion.Reduced;
    /// <summary>Closing the window now would lose the CD.</summary>
    public bool Stays => Step is BurnStep.Burning or BurnStep.Checking;
    public bool IsOver => Step is BurnStep.Done;
    public bool HasFailed => Step is BurnStep.Failed;
    public string CloseLabel => IsOver ? "Done" : "Cancel";

    public string Status => Step switch
    {
        BurnStep.Preparing => $"Getting the music · {Progress:0%}",
        BurnStep.Burning when Left() is { } minutes => $"Burning · {(minutes <= 1 ? "about a minute" : $"about {minutes} minutes")} left",
        BurnStep.Burning => "Burning",
        BurnStep.Checking => "Checking the CD",
        BurnStep.Done => "Your CD is ready.",
        BurnStep.Failed => Error ?? "",
        _ => Disc switch
        {
            CdDisc.Blank => "Ready to burn",
            CdDisc.NotBlank => "This CD isn’t blank.",
            CdDisc.NoBurner => "Connect a CD burner.",
            _ => "Insert a blank CD.",
        },
    };

    /// <summary>Null in the first moments, while the burner fills its own memory and it would be a guess.</summary>
    private int? Left() => Progress < 0.02 ? null : (int)Math.Ceiling(_time.GetElapsedTime(_began).TotalMinutes * (1 - Progress) / Progress);

    /// <summary>Looks into the burner until the window closes, so a new disc shows by itself.</summary>
    private async Task Watch()
    {
        while (!_closed.IsCancellationRequested)
        {
            if (CanChange) Disc = await Task.Run(_burner.Look);
            await Task.Delay(LookEvery, _time, _closed.Token);
        }
    }

    private bool CanBurn => CanChange && Disc == CdDisc.Blank && Ends.Count > 0;

    [RelayCommand(CanExecute = nameof(CanBurn))]
    private async Task Burn()
    {
        var going = Rows.Where(r => r.Goes).ToList();
        var artists = going.Select(r => r.Track.ArtistLine()).Distinct().ToList();
        var job = new CdJob(_api, new CdName(string.IsNullOrWhiteSpace(Title) ? "CD" : Title.Trim(), artists.Count == 1 ? artists[0] : "Various Artists"),
            going.Select(r => new CdTrack(r.Track.Id, new CdName(r.Track.Title, r.Track.ArtistLine()))).ToList(), HasPauses ? PauseSeconds : 0);
        (Error, Progress, Burned) = (null, 0, 0);
        Step = BurnStep.Preparing;
        Arrange();
        var worked = await Guard.Run(() => CdBurn.Run(job, _burner, p => Avalonia.Threading.Dispatcher.UIThread.Post(() => Show(p, going)), _closed.Token), "burn a CD", e =>
            Error = e is CoralApiException ? Guard.DialogText(e) : e is IOException ? $"The CD didn’t work out. {e.Message}" : $"The CD didn’t work out. {Guard.Unexpected}");
        foreach (var row in going) row.IsBurning = false;
        if (_closed.IsCancellationRequested) return;
        Step = worked ? BurnStep.Done : BurnStep.Failed;
        if (!worked) Arrange();
    }

    private void Show(CdProgress p, IReadOnlyList<BurnRow> going)
    {
        // The last ones can come after the end
        if (Step is not (BurnStep.Preparing or BurnStep.Burning or BurnStep.Checking)) return;
        var step = p.Step switch { CdStep.Preparing => BurnStep.Preparing, CdStep.Burning => BurnStep.Burning, _ => BurnStep.Checking };
        if (step == BurnStep.Burning && Step != step) _began = _time.GetTimestamp();
        Progress = p.Done;
        Step = step;
        if (step == BurnStep.Preparing) return;
        Burned = step == BurnStep.Checking ? Ends[^1] : p.Done * Ends[^1];
        for (var i = 0; i < going.Count; i++)
            going[i].IsBurning = step == BurnStep.Burning && Burned < Ends[i] && (i == 0 || Burned >= Ends[i - 1]);
        Now = going.FirstOrDefault(r => r.IsBurning);
    }

    public void Close() => _closed.Cancel();
}

public sealed partial class ShellViewModel
{
    /// <summary>Burn to CD…: only Windows' burning is built so far.</summary>
    private MenuEntry? BurnEntry(string name, Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks) => !OperatingSystem.IsWindows() ? null
        : new("Burn to CD…", Icons.Disc, () => OpenBurn(name, tracks).Forget()) { Greyed = Offline };

    internal Task OpenBurn(string name, Func<Task<IReadOnlyList<SimpleTrackDto>>> load) => Guarded(async () =>
    {
        if (Offline || Api is not { } api || !OperatingSystem.IsWindows()) return;
        var tracks = await load();
        if (Api == api && tracks.Count > 0) Modal = new BurnCdDialog(api, new WindowsCdBurner(), name, tracks);
    });
}
