using System.Collections.ObjectModel;
using System.Globalization;
using System.Net;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

public enum SaveResult { Saved, Changed, Failed }

/// <summary>Mixes and their tracklists: which tracks have one, the offers, and every change to one.</summary>
public sealed partial class ShellViewModel
{
    public const string TracklistChanged = "The tracklist changed. Try again.";
    public const string CantUndo = "Couldn’t undo. The tracklist changed.";
    public const string TracklistNotSaved = "Couldn’t save the tracklist. Try again.";

    /// <summary>Longer tracks can get a tracklist: the server takes the others for tunes.</summary>
    private const int MinMixSeconds = 15 * 60;

    private Dictionary<Guid, MixSummaryDto> _mixes = [];
    /// <summary>What the searches found that ended while the app ran, until the user has seen it.</summary>
    private readonly Dictionary<Guid, MixFound> _found = [];
    private HashSet<Guid> _offered = [];
    /// <summary>The tracks in Mixes; null until the first answer.</summary>
    private HashSet<Guid>? _inMixes;
    private Task<IReadOnlyList<TrackDto>>? _mixTracks;
    private int _mixTracksVersion;
    /// <summary>How many tunes each tracklist has, for the rows that show it.</summary>
    private readonly Dictionary<Guid, MixFound> _counts = [];
    private readonly HashSet<Guid> _toCount = [];
    private bool _counting;

    /// <summary>A tracklist was made, changed or removed, or the offers changed.</summary>
    public event Action? MixesChanged;

    public bool IsOffered(Guid trackId) => _offered.Contains(trackId);

    /// <summary>What Coral does with the track's tracklist; null when it has none.</summary>
    public MixState? MixStateOf(Guid trackId) => _mixes.GetValueOrDefault(trackId)?.State;

    /// <summary>How far Coral is with finding the mix's tracks; null when that isn't known.</summary>
    public MixProgressDto? MixProgressOf(Guid trackId) => _mixes.GetValueOrDefault(trackId)?.Progress;

    public MixFound? MixFoundIn(Guid trackId) => _found.GetValueOrDefault(trackId);

    /// <summary>Every track in Mixes, loaded once and again when the library or Mixes changed.</summary>
    internal Task<IReadOnlyList<TrackDto>> MixTracks()
    {
        if (_mixTracks is { IsFaulted: false, IsCanceled: false } known && _mixTracksVersion == LibraryVersion) return known;
        _mixTracksVersion = LibraryVersion;
        return _mixTracks = Api!.MixTracks();
    }

    /// <summary>After a mix's artist: its tracklist, or making one.</summary>
    internal ArtistLink MixLink(SimpleTrackDto t)
    {
        var before = t.ArtistLine().Length > 0 ? " · " : "";
        return _mixes.ContainsKey(t.Id) ? new(TracklistText(t.Id), before, () => OpenMix(t.Id))
            : new("Make a tracklist", before, () => MakeTracklists([t.Id]).Forget());
    }

    private string TracklistText(Guid trackId)
    {
        var state = MixStateOf(trackId);
        if (state is MixState.Searching or MixState.Waiting or MixState.Learning) return "Finding the tracks";
        if (_counts.TryGetValue(trackId, out var count))
            return count.Total == 0 ? "No tracks found" : $"{count.Known} of {ModelExtensions.Count(count.Total, "track")} known";
        if (state == MixState.Ready && _toCount.Add(trackId)) CountTunes().Forget();
        return "Tracklist";
    }

    /// <summary>One tracklist after another; each shows on its row when it comes.</summary>
    private async Task CountTunes()
    {
        if (_counting || Api is not { } api) return;
        _counting = true;
        try
        {
            // The rows that asked are still being made
            await Task.Yield();
            while (_toCount.Count > 0)
            {
                var id = _toCount.First();
                var mix = await api.Mix(id);
                _toCount.Remove(id);
                _counts[id] = MixFound.Of(mix);
                MixesChanged?.Invoke();
            }
        }
        catch (CoralApiException e)
        {
            _toCount.Clear();
            Console.Error.WriteLine($"[Coral] tracklist counts: {e.Message}");
        }
        finally
        {
            _counting = false;
        }
    }

    /// <summary>After sign-in, and when the server tells of a change. A failure leaves what is known.</summary>
    public async Task LoadMixes()
    {
        if (Api is not { } api) return;
        try
        {
            var list = await api.Mixes();
            var ended = list.Mixes.Where(m => m.State == MixState.Ready && MixStateOf(m.TrackId) == MixState.Searching).Select(m => m.TrackId).ToList();
            _mixes = list.Mixes.ToDictionary(m => m.TrackId);
            _offered = list.Suggested.ToHashSet();
            var moved = _inMixes?.SetEquals(list.InMixes) == false;
            _inMixes = list.InMixes.ToHashSet();
            foreach (var id in _found.Keys.Where(id => MixStateOf(id) != MixState.Ready).ToList()) _found.Remove(id);
            try
            {
                foreach (var id in ended) SearchEnded(await api.Mix(id));
            }
            finally
            {
                MixesChanged?.Invoke();
            }
            // The Mixes page and the artist pages list other tracks now
            if (moved) LibraryChanged();
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] mixes: {e.Message}");
        }
    }

    internal void MixMoved(Guid trackId, MixProgressDto progress)
    {
        if (MixStateOf(trackId) != MixState.Searching) return;
        _mixes[trackId] = _mixes[trackId] with { Progress = progress };
        MixesChanged?.Invoke();
    }

    /// <summary>The album's card tells what was found. Where that isn't open, a toast does; the mix's own page shows the tracks.</summary>
    private void SearchEnded(MixDto mix)
    {
        var id = mix.Track.Id;
        if (CurrentPage is MixPageViewModel page && page.Id == id) return;
        var found = _found[id] = MixFound.Of(mix);
        if (CurrentPage is AlbumPageViewModel album && album.Tracks.Any(t => t.Track.Id == id)) return;
        ShowToast(new ToastViewModel(null, $"Scan complete. {found.Text}", null)
        {
            Icon = Icons.Waveform, Detail = mix.Track.Title, Pill = "Go to tracklist", QuietPill = true, PillAction = () => OpenMix(id),
        });
    }

    internal void HideFound(IEnumerable<Guid> trackIds)
    {
        foreach (var id in trackIds) _found.Remove(id);
        MixesChanged?.Invoke();
    }

    private void ClearMixes()
    {
        _mixes = [];
        _found.Clear();
        _offered = [];
        _inMixes = null;
        _mixTracks = null;
        _counts.Clear();
        _toCount.Clear();
        _saved = null;
        Player.Mix = null;
    }

    internal async Task MixChanged(Guid trackId)
    {
        _counts.Remove(trackId);
        await LoadMixes();
        if (Player.Mix?.Track.Id == trackId) await LoadPlayingMix(again: true);
        if (CurrentPage is MixPageViewModel page && page.Id == trackId) await page.Refresh();
    }

    /// <summary>The player gets the playing mix's tracklist once, and works from it.</summary>
    private async Task LoadPlayingMix(bool again = false)
    {
        var id = Player.Current?.Track.Id;
        if (id is not { } trackId || !_mixes.ContainsKey(trackId))
        {
            Player.Mix = null;
            return;
        }
        if (!again && Player.Mix?.Track.Id == trackId || Api is not { } api) return;
        try
        {
            var mix = await api.Mix(trackId);
            if (Player.Current?.Track.Id == trackId) Player.Mix = mix;
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] tracklist: {e.Message}");
        }
    }

    public void OpenMix(Guid trackId)
    {
        HideFound([trackId]);
        Navigate(new MixPageViewModel(this, trackId));
    }

    /// <summary>Plays the mix from a time: a seek when it already plays.</summary>
    public void PlayMix(MixDto mix, int at)
    {
        if (Player.Current?.Track.Id == mix.Track.Id)
        {
            Player.Seek(at);
            Player.SetPaused(false);
        }
        else Player.Play([new Playback.QueueItem(mix.Track.Simple(), null)], at: at);
    }

    // MARK: Menus

    /// <summary>A mix opens its tracklist. Another track too long to be one tune can get one.</summary>
    private MenuEntry? TracklistEntry(SimpleTrackDto t) =>
        _mixes.ContainsKey(t.Id) ? CurrentPage is MixPageViewModel page && page.Id == t.Id ? null : new("Go to tracklist", Icons.Waveform, () => OpenMix(t.Id))
        : t.DurationInSeconds > MinMixSeconds ? new("Make a tracklist", Icons.Sparkle, () => MakeTracklists([t.Id]).Forget()) { Greyed = Offline }
        : null;

    /// <summary>What the server doesn't count as a mix can be added, over 15 minutes.</summary>
    private MenuEntry? MixesEntry(SimpleTrackDto t) =>
        _inMixes?.Contains(t.Id) == true ? new("Remove from Mixes", Icons.Minimize, () => MarkMix(t, false).Forget()) { Greyed = Offline }
        : t.DurationInSeconds > MinMixSeconds ? new("Add to Mixes", Icons.Plus, () => MarkMix(t, true).Forget()) { Greyed = Offline }
        : null;

    /// <summary>The mix's own page: the track's menu, then what to do with its tracklist.</summary>
    private IReadOnlyList<MenuEntry> MixMenu(MixDto mix) =>
    [
        ..TrackMenu(new TrackTarget(mix.Track.Simple())),
        MenuEntry.Separator,
        new("Find tracks again", Icons.Search, () => FindAgain(mix.Track.Id).Forget()) { Greyed = Offline },
        new("Remove tracklist", Icons.Trash, () => RemoveTracklist(mix).Forget()) { Destructive = true, Greyed = Offline },
    ];

    // MARK: Changes

    /// <summary>Puts a track in Mixes or takes it out, with Undo. Its tracklist stays stored.</summary>
    private Task MarkMix(SimpleTrackDto t, bool isMix, bool undo = false) => Guarded(async () =>
    {
        await Api!.MarkMixes([t.Id], isMix);
        await LoadMixes();
        if (!undo) ShowToast(new ToastViewModel(AlbumArt(t.Album.Id), isMix ? "Added to Mixes" : "Removed from Mixes", () => MarkMix(t, !isMix, undo: true)));
    }, failed: "Can’t change Mixes. Try again.");

    /// <summary>Coral looks for the tunes. One mix opens its page, where the work shows.</summary>
    public Task MakeTracklists(IReadOnlyList<Guid> trackIds) => Guarded(async () =>
    {
        await Api!.MakeTracklists(trackIds);
        await LoadMixes();
        if (trackIds is [var one]) OpenMix(one);
        else ShowToast(new ToastViewModel(null, $"Finding the tracks in {trackIds.Count} mixes", null) { Icon = Icons.Waveform });
    });

    public Task HideOffer(IReadOnlyList<Guid> trackIds) => Guarded(async () =>
    {
        foreach (var id in trackIds) await Api!.RemoveTracklist(id);
        await LoadMixes();
        ShowToast(new ToastViewModel(null, "Hidden", () => Guarded(async () =>
        {
            foreach (var id in trackIds) await Api!.OfferTracklist(id);
            await LoadMixes();
        })) { Icon = Icons.Waveform });
    });

    public Task FindAgain(Guid trackId) => Guarded(async () =>
    {
        await Api!.FindTracksAgain(trackId);
        await MixChanged(trackId);
    });

    private Task RemoveTracklist(MixDto mix) => Guarded(async () =>
    {
        await Api!.RemoveTracklist(mix.Track.Id);
        OpenAlbum(mix.Track.Album.Id);
        await LoadMixes();
        // The server kept the lines
        ShowToast(new ToastViewModel(AlbumArt(mix.Track.Album.Id), "Tracklist removed", () => Guarded(async () =>
        {
            await Api!.MakeTracklists([mix.Track.Id]);
            await LoadMixes();
        })));
    });

    /// <summary>One save after another: each edit starts from the list the one before left. Used on the UI thread only.</summary>
    private Task _lastSave = Task.CompletedTask;

    /// <summary>
    /// Saves the lines <paramref name="edit"/> makes, with Undo. The change shows at once and goes back when it can't be saved.
    /// </summary>
    /// <param name="edit">Gives null when its line is gone (a search or another device replaced it): then nothing is saved.</param>
    /// <param name="quiet">The caller shows why it failed (the import dialog).</param>
    public Task<SaveResult> EditTunes(Guid mixId, Func<IReadOnlyList<MixTuneDto>, IReadOnlyList<MixTuneDto>?> edit, string text, bool quiet = false)
    {
        var open = Known(mixId);
        var save = After(_lastSave);
        _lastSave = save;
        return save;

        async Task<SaveResult> After(Task last)
        {
            // Whatever the save before did, this one starts. Its caller hears of its failure.
            await last.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing | ConfigureAwaitOptions.ContinueOnCapturedContext);
            // The user may have left the page while the save before this one ran
            if ((Known(mixId) ?? open) is not { } before) return SaveResult.Failed;
            if (edit(before.Tunes) is not { } tunes)
            {
                if (!quiet) ShowToast(new ToastViewModel(null, TracklistChanged, null) { Icon = Icons.Waveform });
                return SaveResult.Changed;
            }
            var result = await Save(before, new MixTunesUpdateDto { Revision = before.Revision, Undo = false, Edited = true, Tunes = Sent(tunes) },
                before with { Tunes = Sorted(tunes) }, quiet);
            // Undo puts back only the list this edit left: a change made since, here or on another device, stays
            if (result == SaveResult.Saved && _saved is { } saved)
                ShowToast(new ToastViewModel(AlbumArt(before.Track.Album.Id), text, async () =>
                {
                    // The toast stays when the user goes to another page: then the list as it was saved
                    var now = Known(mixId) ?? saved;
                    await Save(now, new MixTunesUpdateDto { Revision = saved.Revision, Undo = true, Edited = before.Edited, Tunes = Sent(before.Tunes) },
                        now with { Tunes = before.Tunes }, quiet: false);
                }));
            return result;
        }
    }

    /// <summary>The list the last save left, for a mix that is on no page and doesn't play.</summary>
    private MixDto? _saved;

    private MixDto? Known(Guid mixId) => (CurrentPage as MixPageViewModel)?.Mix is { } mix && mix.Track.Id == mixId ? mix
        : Player.Mix?.Track.Id == mixId ? Player.Mix : _saved?.Track.Id == mixId ? _saved : null;

    private void Show(MixDto mix)
    {
        if (CurrentPage is MixPageViewModel page && page.Id == mix.Track.Id) page.Show(mix);
        if (Player.Mix?.Track.Id == mix.Track.Id) Player.Mix = mix;
    }

    private async Task<SaveResult> Save(MixDto before, MixTunesUpdateDto update, MixDto shown, bool quiet)
    {
        Show(shown);
        try
        {
            _saved = await Api!.SaveTunes(before.Track.Id, update);
            Show(_saved);
            return SaveResult.Saved;
        }
        catch (Exception e)
        {
            Show(before);
            var changed = e is CoralApiException { Status: HttpStatusCode.Conflict };
            Guard.Log("save the tracklist", e);
            if (changed) await MixChanged(before.Track.Id);
            if (!quiet && !(ServerRestarting && e is CoralApiException)) ShowToast(new ToastViewModel(null, !changed ? TracklistNotSaved : update.Undo ? CantUndo : TracklistChanged, null) { Icon = Icons.Waveform });
            return changed ? SaveResult.Changed : SaveResult.Failed;
        }
    }

    private static List<MixTuneDto> Sorted(IEnumerable<MixTuneDto> tunes) => tunes.OrderBy(t => t.Start).ToList();

    private static List<MixTuneUpdateDto> Sent(IEnumerable<MixTuneDto> tunes) => Sorted(tunes).Select(t => new MixTuneUpdateDto
    {
        Id = t.Id, Start = t.Start, TrackId = t.Track?.Id, Artist = t.Artist, Title = t.Title, Maybe = t.Maybe, Over = t.Over, ByUser = t.ByUser,
        Matches = t.Matches.Select(m => m.Id).ToList(),
    }).ToList();

    /// <summary>A line of its own. The server gives it another id when it saves it.</summary>
    internal static MixTuneDto NewTune(int start) => new()
    {
        Id = Guid.NewGuid(), Start = start, End = start, Maybe = false, Over = false, ByUser = false, Matches = [],
    };
}

/// <summary>A mix's page: its header, what Coral does with it, and its tracklist.</summary>
public sealed partial class MixPageViewModel : PageViewModel
{
    /// <summary>The hub tells of every change but the count of a library being learned.</summary>
    private static readonly TimeSpan LearningCheck = TimeSpan.FromSeconds(5);

    public MixPageViewModel(ShellViewModel shell, Guid id) : base(shell)
    {
        Id = id;
        Tracklist = new TracklistViewModel(shell, follow: false);
    }

    public override bool HasSkeleton => true;
    public override bool ShowsLibrary => true;
    public override NavSection Section => NavSection.Mixes;
    public override Uri? LightingCover => Mix is { } m ? Shell.AlbumArt(m.Track.Album.Id, "Medium") : null;
    public override string Heading => "Tracklist";

    public Guid Id { get; }
    public TracklistViewModel Tracklist { get; }

    [ObservableProperty] private MixDto? _mix;

    public Uri? Cover => Mix is { } m ? Shell.AlbumArt(m.Track.Album.Id, "Original") : null;
    public string Title => Mix?.Track.Title ?? "";
    public string ArtistLine => Mix?.Track.ArtistLine() ?? "";
    /// <summary>A "Maybe" is never counted as known.</summary>
    private int Known => Mix?.Tunes.Count(t => t.HasName() && !t.Maybe) ?? 0;
    private int Maybe => Mix?.Tunes.Count(t => t.HasName() && t.Maybe) ?? 0;
    public string Details => Mix is { } m
        ? string.Join(" · ", new[] { "Mix", ModelExtensions.Clock(m.Track.DurationInSeconds), 
            Known + Maybe > 0 ? $"{Known} of {ModelExtensions.Count(m.Tunes.Count, "track")} known" : "", Maybe > 0 ? $"{Maybe} maybe" : "" }.Where(s => s.Length > 0))
        : "";
    public bool HasLines => Mix is { Tunes.Count: > 0 };

    /// <summary>What Coral does, beside the spinner; null when it does nothing.</summary>
    public string? Work => Mix is not { Problem: null } m ? null : m.State switch
    {
        MixState.Searching when Shell.MixProgressOf(Id) is { } progress => $"{progress.FoundSoFar()} {progress.Searched()}",
        MixState.Searching => "Finding the tracks in this mix. This can take a few minutes.",
        MixState.Waiting => "Waiting for another mix to finish.",
        MixState.Learning => string.Create(CultureInfo.InvariantCulture, $"Coral is still learning your library: {m.Learning?.Done ?? 0:N0} of {m.Learning?.Total ?? 0:N0} tracks.")
            + (m.Learning?.SecondsLeft is { } left ? $" About {ModelExtensions.Length(left)} left." : ""),
        _ => null,
    };

    public bool Failed => Mix is { State: MixState.Failed or MixState.SearchFailed, Problem: null };
    public string? Problem => !Failed ? Mix?.Problem : Mix!.State == MixState.Failed ? "Coral can’t read this file." : "Couldn’t look for the tracks. Try again.";
    public bool FoundNothing => Mix is { State: MixState.Ready } && Known + Maybe == 0;

    private bool Playing => Shell.Player.Current?.Track.Id == Id;
    public bool ShowsPause => Playing && !Shell.Player.Paused;
    private bool _hooked;

    protected override async Task Load()
    {
        Show(await Api.Mix(Id));
        if (!_hooked)
        {
            _hooked = true;
            Shell.MixesChanged += () => OnPropertyChanged(nameof(Work));
            Shell.Player.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(Shell.Player.Paused)) OnPropertyChanged(nameof(ShowsPause));
                else if (e.PropertyName is nameof(Shell.Player.Position) or nameof(Shell.Player.Mix) && Shell.CurrentPage == this) Tracklist.Follow();
            };
        }
        if (Mix is { State: MixState.Learning, Problem: null }) LookAgain().Forget();
    }

    private bool _looking;

    private async Task LookAgain()
    {
        if (_looking) return;
        _looking = true;
        await Task.Delay(LearningCheck, Shell.Player.Time);
        _looking = false;
        if (Shell.CurrentPage == this && Shell.Api is not null) await Refresh();
    }

    internal void Show(MixDto mix)
    {
        var first = Mix is null;
        Mix = mix;
        Tracklist.Show(mix);
        Tracklist.Follow();
        OnPropertyChanged(string.Empty);
        if (first) Shell.Lighting?.SetPage(LightingCover);
    }

    public override void PlayerChanged()
    {
        OnPropertyChanged(nameof(ShowsPause));
        Tracklist.Follow();
    }

    [RelayCommand]
    private void PlayOrPause()
    {
        if (Playing) Shell.Player.Toggle();
        else if (Mix is { } mix) Shell.PlayMix(mix, 0);
    }

    /// <summary>The artist line, as on an album: one artist opens, more can be chosen from.</summary>
    [RelayCommand]
    private void OpenArtist()
    {
        if (Mix is not { } mix) return;
        var main = mix.Track.Artists.Where(a => a.Role == ArtistRole.Main).ToList();
        Shell.ChooseArtist((main.Count > 0 ? main : mix.Track.Artists)
            .Select(a => new SimpleArtistDto { Id = a.Id, Name = a.Name, Favorited = a.Favorited }).Where(a => !a.IsVariousArtists()).ToList());
    }

    [RelayCommand] private void FindAgain() => Shell.FindAgain(Id).Forget();
    [RelayCommand] private void Import() => Shell.Modal = new TracklistTextDialog(Shell, Id);

    [RelayCommand]
    private Task Export() => Shell.Guarded(async () => Shell.Modal = new TracklistTextDialog(Shell, Id, Title, await Api.TracklistText(Id)));
}

/// <summary>The lines of a mix, on its page and beside the player.</summary>
/// <param name="follow">Beside the player: it fades what has played, tells when the next tune comes, and stays with the mix.</param>
public sealed class TracklistViewModel(ShellViewModel shell, bool follow)
{
    public bool Follows => follow;
    public ObservableCollection<TuneRowViewModel> Rows { get; } = [];
    private MixDto? _mix;

    /// <summary>Another tune plays: the panel brings its row into view.</summary>
    public event Action<TuneRowViewModel>? Moved;
    private TuneRowViewModel? _now;

    public void Show(MixDto? mix)
    {
        _mix = mix;
        Rows.ShowInstead(mix?.Tunes.Select(t => new TuneRowViewModel(shell, mix, t, follow)).ToList() ?? []);
        _now = null;
    }

    /// <summary>The player moved on: which row plays, what has played, and the time to the next tune.</summary>
    public void Follow()
    {
        var now = _mix is not null && shell.Player.ShownMix?.Track.Id == _mix.Track.Id ? _mix.TuneAt(shell.Player.Position + 0.5) : null;
        var at = now is null ? -1 : Rows.ToList().FindIndex(r => r.Tune.Id == now.Id);
        var next = at < 0 ? -1 : Rows.ToList().FindIndex(at + 1, r => !r.Tune.Over);
        for (var i = 0; i < Rows.Count; i++)
        {
            Rows[i].IsPlaying = i == at;
            Rows[i].Done = follow && i < at;
            Rows[i].Next = follow && i == next ? $"in {ModelExtensions.Clock(Rows[i].Tune.Start - shell.Player.Position)}" : null;
        }
        if (at < 0 || Rows[at] == _now) return;
        _now = Rows[at];
        Moved?.Invoke(_now);
    }
}

/// <summary>A 52px row of a tracklist: the start time, the tune, and what Coral isn't sure of.</summary>
public sealed partial class TuneRowViewModel(ShellViewModel shell, MixDto mix, MixTuneDto tune, bool panel) : ObservableObject, IInPlace<TuneRowViewModel>
{
    private MixDto _mix = mix;
    public MixTuneDto Tune { get; private set; } = tune;

    /// <summary>For the key and BPM cells; null for a tune the library doesn't have.</summary>
    public TrackRowViewModel? Track => Tune.Track is { } t ? new TrackRowViewModel(t.Simple(), 0, null, null, () => { }) : null;
    public bool HasTrack => Tune.Track is not null;
    public Uri? Cover => Tune.Track is { } t ? shell.AlbumArt(t.Album.Id) : null;
    public string Title => Tune.Name();
    public bool Unknown => !Tune.HasName();
    /// <summary>A name that isn't sure, or "ID - ID", is in the secondary colour.</summary>
    public bool Unsure => Unknown || Tune.Maybe;

    public string Time => Tune.Over ? "w/" : ModelExtensions.Clock(Tune.Start);
    public string TimeName => $"Start time {ModelExtensions.Clock(Tune.Start)}";

    private int Matches => Tune.Matches.Count;
    private string MatchCount => $"{Matches} matches";
    public bool Maybe => Tune.Maybe;
    public bool HasChoice => Tune.Maybe && Matches > 1;
    public string MaybeText => HasChoice ? panel ? $"Maybe · {Matches}" : $"Maybe · {MatchCount}" : "Maybe";
    public string MaybeName => HasChoice ? $"Maybe. {MatchCount}. Choose track" : "Maybe";

    public string Subtitle => string.Join(" · ", new[] { Tune.By(), Next ?? "" }.Where(s => s.Length > 0));
    public bool HasSubtitle => Subtitle.Length > 0 || Maybe;

    [ObservableProperty] private bool _isPlaying;
    [ObservableProperty] private bool _done;
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Subtitle), nameof(HasSubtitle))] private string? _next;

    public bool Become(TuneRowViewModel next)
    {
        _mix = next._mix;
        Tune = next.Tune;
        IsEditing = false;
        OnPropertyChanged(string.Empty);
        return true;
    }

    [RelayCommand] private void Play() => shell.PlayMix(_mix, Tune.Start);
    [RelayCommand] private void Choose() => Choose(Tune);

    // MARK: The start time

    [ObservableProperty] private bool _isEditing;
    [ObservableProperty] private string _timeText = "";

    [RelayCommand]
    private void EditTime()
    {
        TimeText = ModelExtensions.Clock(Tune.Start);
        IsEditing = true;
    }

    /// <summary>The arrows in the time field: a second, with Shift ten.</summary>
    public void Nudge(int seconds)
    {
        if (Parse(TimeText) is { } at) TimeText = ModelExtensions.Clock(Math.Clamp(at + seconds, 0, _mix.Track.DurationInSeconds));
    }

    /// <summary>Enter or leaving the field. A time that can't be read changes nothing.</summary>
    public void SaveTime()
    {
        if (!IsEditing) return;
        IsEditing = false;
        if (Parse(TimeText) is not { } at || at == Tune.Start) return;
        var id = Tune.Id;
        var was = Tune.Start;
        // The ones played over it ("w/") keep its time
        shell.EditTunes(_mix.Track.Id, tunes =>
        {
            if (tunes.All(t => t.Id != id)) return null;
            var moving = false;
            return tunes.Select(t =>
            {
                moving = t.Id == id || moving && t.Over && t.Start == was;
                return moving ? t with { Start = at } : t;
            }).ToList();
        }, $"Moved to {ModelExtensions.Clock(at)}").Forget();
    }

    private int? Parse(string text)
    {
        var parts = text.Trim().Split(':');
        if (parts.Length is < 2 or > 3 || parts.Any(p => p.Length is 0 or > 3 || !p.All(char.IsAsciiDigit))) return null;
        var at = parts.Aggregate(0, (sum, p) => sum * 60 + int.Parse(p, CultureInfo.InvariantCulture));
        return at <= _mix.Track.DurationInSeconds ? at : null;
    }

    // MARK: The menu

    // The row can get another line while its menu or dialog is open, so these keep the line they were opened for

    private void Choose(MixTuneDto tune) => shell.Modal = new PickTuneDialog(shell, tune, Set);

    /// <param name="to">The line as it will be, with its own id.</param>
    private void Set(MixTuneDto to, string text) => shell.EditTunes(_mix.Track.Id,
        tunes => tunes.Any(t => t.Id == to.Id) ? tunes.Select(t => t.Id == to.Id ? to with { Start = t.Start } : t).ToList() : null, text).Forget();

    public IReadOnlyList<MenuEntry> Menu()
    {
        var (mix, tune) = (_mix, Tune);
        List<MenuEntry> menu = [new("Play the mix from here", Icons.Play, () => shell.PlayMix(mix, tune.Start))];
        if (tune.Track is { } track)
        {
            menu.Add(new("Play this track", Icons.Note, () => shell.Play([track.Simple()], 0, null)));
            menu.Add(new("Go to album", Icons.GoToAlbum, () => shell.OpenAlbum(track.Album.Id)) { Detail = track.Album.Name });
        }
        menu.Add(MenuEntry.Separator);
        if (tune.Maybe)
        {
            menu.Add(new("This is right", Icons.Check, () => Set(tune with { Maybe = false }, "Saved")));
            menu.Add(MenuEntry.Separator);
        }
        menu.Add(new(Matches > 1 ? "Choose track" : Unknown ? "Name this track" : "Change track", Icons.Rename, () => Choose(tune)) { Detail = Matches > 1 ? MatchCount : null });
        if (!Unknown)
            menu.Add(new("Change to ID - ID", Icons.Search, () => Set(tune with { Track = null, Artist = null, Title = null, Maybe = false, Matches = [] }, "Changed to ID - ID")));
        menu.Add(new("Add a track after this", Icons.Plus, () => shell.EditTunes(mix.Track.Id,
            tunes => [..tunes, ShellViewModel.NewTune((tune.Start + tune.End) / 2)], "Added").Forget()));
        menu.Add(MenuEntry.Separator);
        menu.Add(new("Remove", Icons.Trash, () => shell.EditTunes(mix.Track.Id, tunes => tunes.Any(t => t.Id == tune.Id) ? tunes.Where(t => t.Id != tune.Id).ToList() : null, "Removed").Forget()) { Destructive = true });
        return menu;
    }
}

/// <summary>A row of the Choose track dialog.</summary>
public sealed partial class PickRow(SimpleTrackDto track, Uri? cover, bool chosen, Action pick)
{
    public TrackRowViewModel Row { get; } = new(track, 0, $"{track.ArtistLine()} · {track.Album.Name}", cover, pick);
    public bool Chosen { get; } = chosen;
    [RelayCommand] private void Pick() => pick();
}

/// <summary>Names a line or changes its track: from its matches, the library, or by name.</summary>
public sealed partial class PickTuneDialog : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly MixTuneDto _tune;
    private readonly Action<MixTuneDto, string> _set;
    private readonly bool _choice;
    private int _search;

    public PickTuneDialog(ShellViewModel shell, MixTuneDto tune, Action<MixTuneDto, string> set)
    {
        _shell = shell;
        _tune = tune;
        _set = set;
        _choice = tune.Matches.Count > 1;
        // With matches the field starts empty, and they show until something is typed
        Text = _choice || !tune.HasName() ? "" : string.Join(" - ", new[] { tune.By(), tune.Name() }.Where(s => s.Length > 0));
        ShowRows();
    }

    public string Title => _choice ? "Choose track" : _tune.HasName() ? "Change track" : "Name this track";
    public string Lead => $"At {ModelExtensions.Clock(_tune.Start)}. " +
        (_choice ? "Choose a match, search your library, or write its name." : "Choose it from your library, or write its name.");
    public string MatchCount => $"{_tune.Matches.Count} matches";
    public ObservableCollection<PickRow> Rows { get; } = [];
    public bool ShowsMatches => _choice && string.IsNullOrWhiteSpace(Text);

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowsMatches))] [NotifyCanExecuteChangedFor(nameof(UseNameCommand))] private string _text = "";

    partial void OnTextChanged(string value) => ShowRows();

    private void ShowRows()
    {
        var search = ++_search;
        if (ShowsMatches) Fill(_tune.Matches);
        else if (string.IsNullOrWhiteSpace(Text)) Rows.Clear();
        else Find(search).Forget();
    }

    private async Task Find(int search)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(150));
        if (search != _search || _shell.Api is not { } api) return;
        try
        {
            var found = await api.Search(Text, SearchType.Tracks, 30);
            if (search == _search) Fill(found.Tracks);
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] search a tune: {e.Message}");
        }
    }

    private void Fill(IEnumerable<TrackDto> tracks)
    {
        Rows.Clear();
        foreach (var t in tracks)
            Rows.Add(new PickRow(t.Simple(), _shell.AlbumArt(t.Album.Id), ShowsMatches && !_tune.Maybe && t.Id == _tune.Track?.Id, () => Pick(t)));
    }

    private void Pick(TrackDto t) => Done(_tune with { Track = t, Artist = null, Title = t.Title, Maybe = false });

    private bool HasText => !string.IsNullOrWhiteSpace(Text);

    [RelayCommand(CanExecute = nameof(HasText))]
    private void UseName()
    {
        var parts = System.Text.RegularExpressions.Regex.Match(Text.Trim(), @"^(.*?)\s+[-–—]\s+(.*)$");
        Done(_tune with
        {
            Track = null, Maybe = false, Artist = parts.Success ? parts.Groups[1].Value : "", Title = parts.Success ? parts.Groups[2].Value : Text.Trim(),
        });
    }

    private void Done(MixTuneDto to)
    {
        _shell.Modal = null;
        _set(to, "Saved");
    }
}

/// <summary>Import a tracklist (an empty text to paste into) and Export the tracklist (its text, to copy or save).</summary>
public sealed partial class TracklistTextDialog : ObservableObject
{
    private readonly ShellViewModel _shell;
    private readonly Guid _mixId;
    private readonly string? _name;
    private MixImportDto? _read;
    private int _reading;

    public TracklistTextDialog(ShellViewModel shell, Guid mixId) 
    {
        _shell = shell;
        _mixId = mixId;
    }

    public TracklistTextDialog(ShellViewModel shell, Guid mixId, string name, string text) : this(shell, mixId)
    {
        _name = name;
        Text = text;
    }

    public bool IsExport => _name is not null;
    public bool IsImport => !IsExport;
    public string Title => IsExport ? "Export the tracklist" : "Import a tracklist";
    public string CloseLabel => IsExport ? "Back" : "Cancel";
    public string FileName => $"{_name}.txt";
    public string FieldName => IsExport ? "Tracklist as text" : "Tracklist";
    public string Example => "00:00 Artist - Title\n01:28 ID - ID\n04:15 Artist - Title";

    [ObservableProperty] private string _text = "";
    [ObservableProperty] private string? _status;
    [ObservableProperty] private string? _problem;
    [ObservableProperty] private bool _copied;
    public string CopyLabel => Copied ? "Copied" : "Copy";
    partial void OnCopiedChanged(bool value) => OnPropertyChanged(nameof(CopyLabel));

    partial void OnTextChanged(string value)
    {
        if (IsExport) return;
        _read = null;
        Status = string.IsNullOrWhiteSpace(value) ? null : "Reading…";
        Problem = null;
        ImportCommand.NotifyCanExecuteChanged();
        Read(++_reading).Forget();
    }

    private async Task Read(int reading)
    {
        await Task.Delay(TimeSpan.FromMilliseconds(200));
        if (reading != _reading || string.IsNullOrWhiteSpace(Text) || _shell.Api is not { } api) return;
        try
        {
            var read = await api.ReadTracklist(_mixId, Text);
            if (reading != _reading) return;
            _read = read;
            Problem = null;
            Status = string.Join(". ", new[]
            {
                read.Tunes.Count > 0 ? $"{ModelExtensions.Count(read.Tunes.Count, "track")}, {read.Tunes.Count(t => t.Track is not null)} in your library" : "",
                read.WithoutTime > 0 ? $"Without a time: {read.WithoutTime}" : "",
            }.Where(s => s.Length > 0));
        }
        catch (Exception e)
        {
            Guard.Log("read a tracklist", e);
            if (reading != _reading) return;
            Problem = Guard.DialogText(e);
            Status = null;
        }
        ImportCommand.NotifyCanExecuteChanged();
    }

    private bool HasTunes => _read is { Tunes.Count: > 0 };

    [RelayCommand(CanExecute = nameof(HasTunes))]
    private Task Import() => Guard.Run(async () =>
    {
        var tunes = _read!.Tunes.Select(t => t with { Id = Guid.NewGuid() }).ToList();
        var saved = await _shell.EditTunes(_mixId, _ => tunes, "Imported", quiet: true);
        if (saved == SaveResult.Saved)
        {
            if (_shell.Modal == this) _shell.Modal = null;
        }
        // The text stays. The new revision is loaded, so Import works again.
        else Problem = saved == SaveResult.Changed ? ShellViewModel.TracklistChanged : ShellViewModel.TracklistNotSaved;
    }, "import a tracklist", _ => Problem = ShellViewModel.TracklistNotSaved);

    /// <summary>For the dialog's buttons that need the window (Copy, Save as .txt).</summary>
    internal Task Guarded(Func<Task> call, string what) => _shell.Guarded(call, what: what);
}

/// <summary>On an album's page: Coral takes long tracks for mixes, and the user decides.</summary>
public sealed partial class MixOfferViewModel(ShellViewModel shell, IReadOnlyList<Guid> trackIds)
{
    private bool One => trackIds.Count == 1;
    public IReadOnlyList<Guid> TrackIds => trackIds;
    public string Title => One ? "This looks like a mix." : $"{trackIds.Count} tracks look like mixes.";
    public string Detail => "Coral can detect the tracks if they are in your library.";
    public string Button => One ? "Make a tracklist" : "Make tracklists";

    [RelayCommand] private Task Make() => shell.MakeTracklists(trackIds);
    [RelayCommand] private Task Hide() => shell.HideOffer(trackIds);
}

/// <summary>What a search found. A "Maybe" is counted on its own.</summary>
public sealed record MixFound(int Known, int Maybe, int Total)
{
    public static MixFound Of(MixDto mix) =>
        new(mix.Tunes.Count(t => t.HasName() && !t.Maybe), mix.Tunes.Count(t => t.HasName() && t.Maybe), mix.Tunes.Count);

    public string Text => Known + Maybe == 0 ? "No tracks found"
        : $"{Known} of {ModelExtensions.Count(Total, "track")} found" + (Maybe > 0 ? $", {Maybe} maybe" : "");
}

/// <summary>In the offer's place on an album's page: Coral makes the tracklists, or has just made them.</summary>
/// <param name="State">The mix furthest on: Searching, else Waiting, else Learning. Ready: all are done.</param>
public sealed record MixWorkViewModel(ShellViewModel Shell, Guid TrackId, int Count, MixState State, MixProgressDto? Progress = null, MixFound? Found = null)
{
    /// <summary>What Coral does for these tracks, or what it found; null when there is nothing to tell.</summary>
    public static MixWorkViewModel? For(ShellViewModel shell, IReadOnlyList<Guid> trackIds)
    {
        var working = trackIds.Where(id => shell.MixStateOf(id) is MixState.Searching or MixState.Waiting or MixState.Learning).ToList();
        if (working.Count == 0) return Done(shell, trackIds);
        var state = working.Max(id => shell.MixStateOf(id)!.Value);
        return new(shell, working[0], working.Count, state, working.Count == 1 ? shell.MixProgressOf(working[0]) : null);
    }

    private static MixWorkViewModel? Done(ShellViewModel shell, IReadOnlyList<Guid> trackIds)
    {
        var done = trackIds.Where(id => shell.MixFoundIn(id) is not null).ToList();
        if (done.Count == 0) return null;
        var found = done.Select(id => shell.MixFoundIn(id)!).ToList();
        return new(shell, done[0], done.Count, MixState.Ready, Found: new(found.Sum(f => f.Known), found.Sum(f => f.Maybe), found.Sum(f => f.Total)));
    }

    private bool One => Count == 1;
    public bool IsDone => Found is not null;
    public string Title => State switch
    {
        MixState.Ready => "Scan complete.",
        _ when Progress is { } progress => progress.FoundSoFar(),
        MixState.Learning => "Coral is still learning your library.",
        MixState.Waiting => "Waiting for another mix to finish.",
        _ => One ? "Finding the tracks in this mix." : $"Finding the tracks in {Count} mixes.",
    };
    public string Detail => Found is { } found ? $"{found.Text}."
        : Progress is { } progress ? progress.Searched()
        : (State == MixState.Searching ? "This can take a few minutes. " : "") + "Coral can only find tracks that are in your library.";
    /// <summary>With several mixes, each track's menu has it.</summary>
    public bool CanOpen => One;

    public IRelayCommand OpenCommand => new RelayCommand(() => Shell.OpenMix(TrackId));
    public IRelayCommand HideCommand => new RelayCommand(() => Shell.HideFound(Shell.CurrentPage is AlbumPageViewModel page ? page.Tracks.Select(t => t.Track.Id).ToList() : [TrackId]));
}
