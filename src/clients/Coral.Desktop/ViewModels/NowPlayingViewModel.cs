using System.Collections.ObjectModel;
using System.ComponentModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;

namespace Coral.Desktop.ViewModels;

/// <summary>What the player bar, the Now playing panel and the mini player show and control.</summary>
public sealed partial class NowPlayingViewModel : ObservableObject
{
    private readonly ShellViewModel _shell;
    private Player Player => _shell.Player;

    public NowPlayingViewModel(ShellViewModel shell)
    {
        _shell = shell;
        shell.Player.PropertyChanged += OnPlayer;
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
                RatedPlaying();
                break;
            case nameof(Player.Position):
            case nameof(Player.Duration):
                if (!IsSeeking) OnPropertyChanged(nameof(Progress));
                OnPropertyChanged(nameof(Elapsed));
                OnPropertyChanged(nameof(Remaining));
                OnPropertyChanged(nameof(TimeWidth));
                break;
            case nameof(Player.Shuffle):
                OnPropertyChanged(nameof(Shuffle));
                break;
            case nameof(Player.Repeat):
                OnPropertyChanged(nameof(RepeatOn));
                OnPropertyChanged(nameof(RepeatOne));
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
    public string Title => Track?.Title ?? "";
    public string Artist => Track?.ArtistLine() ?? "";

    // MARK: Player bar links

    /// <summary>"Playing from Late night rollers"; null (no tooltip) when the title falls back to the album.</summary>
    public string? PlayingFromTip => Track is not null && _shell.PlayingFromPlace() is { Name: { } name } ? $"Playing from {name}" : null;
    public string MoreLabel => $"More options for {Title}";
    public string CoverLabel => Track is { } t ? $"Go to album {t.Album.Name}" : "";

    /// <summary>The artist line's names (the main artists, as <see cref="Artist"/>), each its own link.</summary>
    public IReadOnlyList<ArtistLink> ArtistLinks { get; private set; } = [];

    [RelayCommand] private void OpenAlbum() { if (Track is { } t) _shell.OpenAlbum(t.Album.Id); }
    [RelayCommand] private void OpenPlayingFrom() => _shell.OpenPlayingFrom();

    /// <summary>The playlists loaded or changed: a playlist context may now have (or have lost) its name.</summary>
    public void RefreshPlayingFrom() => OnPropertyChanged(nameof(PlayingFromTip));

    private IReadOnlyList<ArtistLink> Links()
    {
        if (Track is not { } t) return [];
        var main = t.Artists.Where(a => a.Role == ArtistRole.Main).ToList();
        var list = main.Count > 0 ? main : t.Artists.ToList();
        return list.Select((a, i) => new ArtistLink(a.Name, i == 0 ? "" : i == list.Count - 1 ? " & " : ", ", () => _shell.OpenArtist(a.Id, a.Name))).ToList();
    }
    public Uri? Cover => Track is { } t ? _shell.AlbumArt(t.Album.Id, "Medium") : null;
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

    /// <summary>Both read h:mm:ss for a track an hour or longer ("0:05:12" then), so the bar stays still.</summary>
    public string Elapsed => ModelExtensions.Time(Player.Position, Long);
    private bool Long => Player.Duration >= 3600;
    public double TimeWidth => Long ? 52 : 36;
    public string Remaining => "-" + ModelExtensions.Time(Math.Max(0, Player.Duration - Player.Position), Long);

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
        try
        {
            await api.SetFavoriteTrack(t.Id, want);
        }
        catch (CoralApiException e)
        {
            Favorited = !want;
            _shell.Failed(e);
        }
    }

    // MARK: Like and Dislike

    /// <summary>The playing track's seed, when it came from More like this, ∞ autoplay or a radio.</summary>
    public RateContext? PlayingRate => Player.PlayingSeed is { } seed ? RateContext.From(seed) : null;
    /// <summary>The player bar shows Dislike and Like.</summary>
    public bool CanRate => PlayingRate is not null;
    public TrackRatingValue? Rating => Track is { } t && PlayingRate is { } c ? _shell.RatingFor(t.Id, c) : null;
    public bool Liked => Rating == TrackRatingValue.Up;
    public bool Disliked => Rating == TrackRatingValue.Down;
    /// <summary>Offline the buttons grey to .4; a click says why.</summary>
    public bool RateGreyed => _shell.Offline;

    [RelayCommand] private Task Like() => Rate(TrackRatingValue.Up);
    [RelayCommand] private Task Dislike() => Rate(TrackRatingValue.Down);

    /// <summary>Choosing the chosen one again clears it.</summary>
    private async Task Rate(TrackRatingValue value)
    {
        if (Track is not { } t || PlayingRate is not { } c) return;
        await _shell.SetRating(t, Rating == value ? null : value, c);
    }

    /// <summary>A rating, the playing track or its seed, or offline changed: the buttons show it.</summary>
    public void RatingChanged()
    {
        OnPropertyChanged(nameof(PlayingRate));
        OnPropertyChanged(nameof(CanRate));
        OnPropertyChanged(nameof(Rating));
        OnPropertyChanged(nameof(Liked));
        OnPropertyChanged(nameof(Disliked));
        OnPropertyChanged(nameof(RateGreyed));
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
    /// <summary>One line under the header; More like this follows.</summary>
    public string UpNextEmpty => "Nothing up next.";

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
        OnPropertyChanged(nameof(Title));
        OnPropertyChanged(nameof(Artist));
        ArtistLinks = Links();
        OnPropertyChanged(nameof(ArtistLinks));
        OnPropertyChanged(nameof(PlayingFromTip));
        OnPropertyChanged(nameof(MoreLabel));
        OnPropertyChanged(nameof(CoverLabel));
        OnPropertyChanged(nameof(Cover));
        OnPropertyChanged(nameof(LargeCover));
        OnPropertyChanged(nameof(IsPlaying));
        OnPropertyChanged(nameof(Progress));
        if (Track?.Id != _favoriteFor)
        {
            _favoriteFor = Track?.Id;
            Favorited = Track?.Favorited ?? false;
        }

        RatedPlaying();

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
                // The queued track this one was recommended from.
                Rate = (Player.SeedFor(t.Id) ?? Player.Current?.Track.Id) is { } seed && seed != t.Id
                    ? new RateContext(TrackRatingSource.MoreLikeThis, SeedTrackId: seed) : null,
            });
        }
        OnPropertyChanged(nameof(HasMoreLikeThis));
        OnPropertyChanged(nameof(NoMoreLikeThis));
        OnPropertyChanged(nameof(CanShowMore));
        // The rows' ratings, so their menus show the chosen one.
        foreach (var c in MoreLikeThis.Select(r => r.Rate).OfType<RateContext>().Distinct()) _ = _shell.LoadRatings(c);
    }

    /// <summary>The playing track changed: its seed's ratings load (once), and the buttons follow.</summary>
    private void RatedPlaying()
    {
        if (PlayingRate is { } c) _ = _shell.LoadRatings(c);
        RatingChanged();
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
