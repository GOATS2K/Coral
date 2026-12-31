using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>What the player bar, the Now playing panel and the mini player show and control.</summary>
public sealed partial class NowPlayingViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private Player Player => _shell.Player;

    public NowPlayingViewModel(ShellViewModel shell)
    {
        _shell = shell;
        SeekBarTime = shell.Prefs.SeekBarTime;
        shell.Player.PropertyChanged += OnPlayer;
        Tracklist = new TracklistViewModel(shell, follow: true);
    }

    private void OnPlayer(object? sender, PropertyChangedEventArgs e)
    {
        switch (e.PropertyName)
        {
            case nameof(Player.Paused):
                OnPropertyChanged(nameof(IsPlaying));
                break;
            case nameof(Player.Context):
                OnPropertyChanged(nameof(PlayingFromTip));
                break;
            case nameof(Player.Position):
            case nameof(Player.Duration):
                if (!IsSeeking) OnPropertyChanged(nameof(Progress));
                OnPropertyChanged(nameof(Elapsed));
                OnPropertyChanged(nameof(EndTime));
                OnPropertyChanged(nameof(TimeWidth));
                RefreshTune();
                if (e.PropertyName == nameof(Player.Duration)) OnPropertyChanged(nameof(LoadedPart));
                break;
            case nameof(Player.LoadedPart):
                OnPropertyChanged(nameof(LoadedPart));
                break;
            case nameof(Player.Mix):
                RefreshTune();
                break;
            case nameof(Player.Shuffle):
                OnPropertyChanged(nameof(Shuffle));
                break;
            case nameof(Player.Repeat):
                OnPropertyChanged(nameof(RepeatOn));
                OnPropertyChanged(nameof(RepeatOne));
                OnPropertyChanged(nameof(UpNextEmpty));
                break;
            case nameof(Player.Autoplay):
                OnPropertyChanged(nameof(Autoplay));
                OnPropertyChanged(nameof(UpNextEmpty));
                break;
            case nameof(Player.RecommendationsLoaded):
                OnPropertyChanged(nameof(NoMoreLikeThis));
                break;
            case nameof(Player.Volume):
                OnPropertyChanged(nameof(Volume));
                break;
            case nameof(Player.Error):
                OnPropertyChanged(nameof(Error));
                OnPropertyChanged(nameof(HasError));
                break;
            case nameof(Player.ShownRecommendations):
            case nameof(Player.CanShowMore):
                RefreshRecommendations();
                break;
        }
    }

    public bool HasTrack => Player.Current is not null;

    /// <summary>Play on (the mini player's artist line shows the device playing).</summary>
    public Coral.Desktop.Playback.RemoteControl PlayOn => _shell.PlayOn;

    /// <summary>The player bar shows from the first queued track on and then stays, even if the queue is cleared.</summary>
    public bool ShowsBar { get; private set; }
    public SimpleTrackDto? Track => Player.Current?.Track;
    /// <summary>The playing queue entry: a new one is a track change (animated).</summary>
    public Guid? Entry => Player.Current?.Id;
    /// <summary>While a mix plays, the tune of the moment; the mix stays in the artist line.</summary>
    public string Title => Tune?.Name() ?? Track?.Title ?? "";
    public string Artist => Tune is { } tune ? string.Join(" · ", new[] { tune.By(), Track!.Title }.Where(s => s.Length > 0)) : Track?.ArtistLine() ?? "";

    /// <summary>Coral isn't sure of the tune of the moment.</summary>
    public bool Maybe => Tune is { Maybe: true };

    // MARK: The tune of the moment

    private MixTuneDto? _tune;
    private MixTuneDto? Tune => _tune;

    /// <summary>The playing mix's tracklist.</summary>
    public TracklistViewModel Tracklist { get; }
    public bool HasTracklist => Player.ShownMix is not null;

    /// <summary>The panel shows the tracklist when a mix starts. Up next stays once picked, until the mix ends.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowsTracklist), nameof(ShowsUpNext))] private bool _upNextPicked;
    public bool ShowsTracklist => HasTracklist && !UpNextPicked;
    public bool ShowsUpNext => !ShowsTracklist;
    [RelayCommand] private void PickTracklist() => UpNextPicked = false;
    [RelayCommand] private void PickUpNext() => UpNextPicked = true;

    /// <summary>The next queued track, below the tracklist.</summary>
    public TrackRowViewModel? AfterMix => UpNext.FirstOrDefault();

    /// <summary>The gaps in the seek bar where tunes begin, 0...1; null outside a mix.</summary>
    public IReadOnlyList<double>? Marks { get; private set; }

    /// <summary>What the seek bar shows under the mouse: "36:37  Quiet Engine".</summary>
    public string? TuneAt(double fraction)
    {
        if (Player.ShownMix is not { } mix) return null;
        var tune = mix.TuneAt(fraction * Player.Duration);
        return $"{ModelExtensions.Clock(fraction * Player.Duration)}  {tune?.Name() ?? "ID - ID"}{(tune is { Maybe: true } ? " · Maybe" : "")}";
    }

    private MixDto? _shown;

    private void RefreshTune()
    {
        if (!ReferenceEquals(_shown, Player.ShownMix))
        {
            if (_shown?.Track.Id != Player.ShownMix?.Track.Id) UpNextPicked = false;
            _shown = Player.ShownMix;
            Tracklist.Show(_shown);
            Marks = _shown is { } mix && Player.Duration > 0 ? mix.Starts().Where(s => s > 0).Select(s => s / Player.Duration).ToList() : null;
            OnPropertyChanged(nameof(Marks));
            OnPropertyChanged(nameof(HasTracklist));
            OnPropertyChanged(nameof(ShowsTracklist));
            OnPropertyChanged(nameof(ShowsUpNext));
        }
        Tracklist.Follow();
        var now = Player.TuneNow;
        if (ReferenceEquals(now, _tune)) return;
        _tune = now;
        RefreshNames();
    }

    private void RefreshNames()
    {
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        OnPropertyChanged(nameof(Maybe));
        ArtistLinks = Links();
        OnPropertyChanged(nameof(ArtistLinks));
        OnPropertyChanged(nameof(PlayingFromTip));
        OnPropertyChanged(nameof(MoreLabel));
        OnPropertyChanged(nameof(CoverLabel));
        OnPropertyChanged(nameof(Cover));
    }

    // MARK: Player bar links

    /// <summary>"Playing from Late night rollers"; null (no tooltip) when the title falls back to the album.</summary>
    public string? PlayingFromTip => Track is not null && Tune is null && _shell.PlayingFromPlace() is { Name: { } name } ? $"Playing from {name}" : null;
    public string MoreLabel => $"More options for {Track?.Title}";
    public string CoverLabel => Tune?.Track is { } tune ? $"Go to album {tune.Album.Name}" : Track is { } t ? $"Go to album {t.Album.Name}" : "";

    /// <summary>The artist line's names (the main artists, as <see cref="Artist"/>), each its own link.</summary>
    public IReadOnlyList<ArtistLink> ArtistLinks { get; private set; } = [];

    [RelayCommand] private void OpenAlbum() { if ((Tune?.Track?.Album.Id ?? Track?.Album.Id) is { } id) _shell.OpenAlbum(id); }
    [RelayCommand] private void OpenPlayingFrom()
    {
        if (Tune is not null) _shell.OpenMix(Track!.Id);
        else _shell.OpenPlayingFrom();
    }

    /// <summary>The playlists loaded or changed: a playlist context may now have (or have lost) its name.</summary>
    public void RefreshPlayingFrom() => OnPropertyChanged(nameof(PlayingFromTip));

    private IReadOnlyList<ArtistLink> Links()
    {
        if (Track is not { } t) return [];
        if (Tune is not null) return [new ArtistLink(Artist, "", () => _shell.OpenMix(t.Id))];
        var main = t.Artists.Where(a => a.Role == ArtistRole.Main).ToList();
        var list = main.Count > 0 ? main : t.Artists.ToList();
        return list.Select((a, i) => new ArtistLink(a.Name, i == 0 ? "" : i == list.Count - 1 ? " & " : ", ", () => _shell.OpenArtist(a.Id, a.Name))).ToList();
    }
    public Uri? Cover => Tune is { } tune ? tune.Track is { } own ? _shell.AlbumArt(own.Album.Id, "Medium") : null : Track is { } t ? _shell.AlbumArt(t.Album.Id, "Medium") : null;
    public Uri? LargeCover => Track is { } t ? _shell.AlbumArt(t.Album.Id, "Original") : null;
    public bool IsPlaying => !Player.Paused;
    /// <summary>Replaces the artist line, in the error colour, until the player skips on.</summary>
    public string? Error => Player.Error;
    public bool HasError => Player.Error is not null;

    [ObservableProperty] private bool _favorited;

    public bool IsSeeking { get; set; }

    /// <summary>0...1; setting it seeks.</summary>
    public double Progress
    {
        get => Player.Duration > 0 ? Math.Clamp(Player.Position / Player.Duration, 0, 1) : 0;
        set
        {
            if (Player.Duration > 0) Player.Seek(value * Player.Duration);
        }
    }

    /// <summary>The loaded part of the track, 0...1; null shows none.</summary>
    public LoadedRange? LoadedPart => Player is { LoadedPart: { } part, Duration: > 0 and var length }
        ? new LoadedRange(Math.Clamp(part.Start / length, 0, 1), Math.Clamp(part.End / length, 0, 1)) : null;

    /// <summary>Both read h:mm:ss for a track an hour or longer ("0:05:12" then), so the bar stays still.</summary>
    public string Elapsed => ModelExtensions.Time(Player.Position, Long);
    private bool Long => Player.Duration >= 3600;

    /// <summary>Room for the longest time of this track, with its minus: -9:59, -59:59, -9:59:59 or -99:59:59.</summary>
    public double TimeWidth => Player.Duration switch
    {
        >= 10 * 3600 => 60,
        >= 3600 => 52,
        >= 10 * 60 => 44,
        _ => 36,
    };

    /// <summary>Settings › Now playing › Time, also switched by a click on the time itself. Kept with the other settings.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(EndTime), nameof(EndTimeTip))] private SeekBarTime _seekBarTime;

    partial void OnSeekBarTimeChanged(SeekBarTime value)
    {
        if (_shell.Prefs.SeekBarTime != value) _shell.SavePrefs(_shell.Prefs with { SeekBarTime = value });
    }

    /// <summary>The time at the right end of the seek bar.</summary>
    public string EndTime => SeekBarTime == SeekBarTime.Total
        ? ModelExtensions.Time(Player.Duration, Long)
        : "-" + ModelExtensions.Time(Math.Max(0, Player.Duration - Player.Position), Long);

    /// <summary>What a click on it does.</summary>
    public string EndTimeTip => SeekBarTime == SeekBarTime.Total ? "Show the time left" : "Show the total time";

    [RelayCommand] private void SwitchSeekBarTime() =>
        SeekBarTime = SeekBarTime == SeekBarTime.Total ? SeekBarTime.Remaining : SeekBarTime.Total;

    public bool Shuffle => Player.Shuffle;
    public bool RepeatOn => Player.Repeat != RepeatMode.Off;
    public bool RepeatOne => Player.Repeat == RepeatMode.One;
    public bool Autoplay => Player.Autoplay;

    public double Volume
    {
        get => Player.Volume;
        set => Player.Volume = value;
    }

    [RelayCommand] private void Toggle() => Player.Toggle();
    [RelayCommand] private void Next() => Player.Next();
    [RelayCommand] private void Previous() => Player.Previous();
    [RelayCommand] private void ToggleShuffle() => Player.Shuffle = !Player.Shuffle;
    [RelayCommand] private void CycleRepeat() => Player.CycleRepeat();
    [RelayCommand] private void ToggleAutoplay() => Player.Autoplay = !Player.Autoplay;
    [RelayCommand] private void ShowMore() => Player.ShowMoreRecommendations();

    [RelayCommand]
    private async Task ToggleFavorite()
    {
        if (Track is not { } t || _shell.Api is not { } api) return;
        var want = !Favorited;
        Favorited = want;
        await _shell.Guarded(() => api.SetFavoriteTrack(t.Id, want), () => Favorited = !want);
    }

    // MARK: Up next and More like this (Now playing panel)

    /// <summary>The next six queued tracks (autoplay items hidden).</summary>
    public ObservableCollection<TrackRowViewModel> UpNext { get; } = [];

    /// <summary>
    /// Drag in the panel: moves Up next row <paramref name="from"/> to before row
    /// <paramref name="slot"/> (the row count: after the last).
    /// </summary>
    public void MoveUpNext(int from, int slot)
    {
        if (from < 0 || from >= UpNext.Count || slot == from || slot == from + 1) return;
        MoveTo(UpNext[from].QueueId, slot, UpNextIds());
    }

    /// <summary>A More like this row dropped into Up next: queued at the drop point.</summary>
    public void InsertIntoUpNext(SimpleTrackDto track, int slot)
    {
        var ids = UpNextIds();
        var added = Player.PlayNext([new QueueItem(track, null)]);
        if (added.Count == 0 || slot <= 0) return; // Play next already puts it first
        MoveTo(added[0], slot, ids);
    }

    private List<Guid> UpNextIds() => UpNext.Select(r => r.QueueId).OfType<Guid>().ToList();

    /// <summary>Moves a queue entry before <paramref name="ids"/>[slot] (or after the last), as the queue counts them.</summary>
    private void MoveTo(Guid? item, int slot, List<Guid> ids)
    {
        if (item is not { } id || ids.Count == 0) return;
        var mine = Player.Queue.Where(q => !q.Auto).Select(q => q.Id).ToList();
        var src = mine.IndexOf(id);
        var anchor = slot < ids.Count ? mine.IndexOf(ids[slot]) : mine.IndexOf(ids[^1]) + 1;
        if (src < 0 || anchor < 0) return;
        Player.Move(src, src < anchor ? anchor - 1 : anchor);
    }
    public bool HasUpNext => UpNext.Count > 0;

    public ObservableCollection<TrackRowViewModel> MoreLikeThis { get; } = [];
    public bool HasMoreLikeThis => MoreLikeThis.Count > 0;

    /// <summary>Nothing queued after this track. With autoplay on, More like this carries on.</summary>
    public bool NoUpNext => HasTrack && !HasUpNext;
    /// <summary>
    /// One line under the header. More like this plays only with repeat off, and goes on from the last track the user queued.
    /// </summary>
    public string UpNextEmpty => Autoplay && !RepeatOn && Player.Queue.LastOrDefault(q => !q.Auto) is { } last
        ? $"The queue is empty, playing more like {last.Track.Title}."
        : "The queue is empty.";

    /// <summary>The recommendations came back empty: the track hasn't been analysed.</summary>
    public bool NoMoreLikeThis => HasTrack && !HasMoreLikeThis && Player.RecommendationsLoaded;
    public bool CanShowMore => Player.CanShowMore;

    private Guid? _favoriteFor;

    /// <summary>The queue or playing track changed.</summary>
    public void Refresh()
    {
        OnPropertyChanged(nameof(HasTrack));
        if (!ShowsBar && Player.Queue.Count > 0)
        {
            ShowsBar = true;
            OnPropertyChanged(nameof(ShowsBar));
        }
        OnPropertyChanged(nameof(Track));
        _tune = Player.TuneNow;
        RefreshNames();
        RefreshTune();
        OnPropertyChanged(nameof(LargeCover));
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(Progress));
        if (Track?.Id != _favoriteFor)
        {
            _favoriteFor = Track?.Id;
            Favorited = Track?.Favorited ?? false;
        }

        UpNext.Clear();
        if (Player.Index is { } i)
        {
            var n = 0;
            for (var k = i + 1; k < Player.Queue.Count && n < 6; k++)
            {
                var item = Player.Queue[k];
                if (item.Auto) continue;
                var index = k;
                // A queue row, so its menu is the Queue's (Remove from queue; Play next moves it, no second copy).
                UpNext.Add(new TrackRowViewModel(item.Track, n++, item.Track.ArtistLine(), _shell.AlbumArt(item.Track.Album.Id), () => Player.Jump(index))
                {
                    QueueId = item.Id,
                });
            }
        }
        OnPropertyChanged(nameof(HasUpNext));
        OnPropertyChanged(nameof(NoUpNext));
        OnPropertyChanged(nameof(UpNextEmpty));
        OnPropertyChanged(nameof(AfterMix));
        RefreshRecommendations();
    }

    private void RefreshRecommendations()
    {
        MoreLikeThis.Clear();
        var n = 0;
        foreach (var t in Player.ShownRecommendations)
        {
            var track = t;
            MoreLikeThis.Add(new TrackRowViewModel(t, n++, t.ArtistLine(), _shell.AlbumArt(t.Album.Id), () => Player.PlayRecommendation(track, null))
            {
                IsPlaying = Player.Current is { Auto: true } c && c.Track.Id == t.Id,
            });
        }
        OnPropertyChanged(nameof(HasMoreLikeThis));
        OnPropertyChanged(nameof(NoMoreLikeThis));
        OnPropertyChanged(nameof(CanShowMore));
    }
}

/// <summary>One artist name on the player bar's artist line, after its separator (", " or " & ").</summary>
public sealed partial class ArtistLink(string name, string before, Action open)
{
    public string Name { get; } = name;
    public string Before { get; } = before;
    public bool HasBefore => Before.Length > 0;

    [RelayCommand]
    private void Open() => open();
}
