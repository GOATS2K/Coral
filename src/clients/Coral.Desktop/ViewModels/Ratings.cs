using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>What a track was recommended from: a seed track (More like this, autoplay, radio) or a playlist.</summary>
public sealed record RateContext(TrackRatingSource Source, Guid? SeedTrackId = null, Guid? PlaylistId = null)
{
    public static RateContext From(RateSeed seed) => new(seed.Source, SeedTrackId: seed.TrackId);
}

/// <summary>
/// Like and Dislike (plan 323), as the web's lib/ratings.ts: the user's ratings by seed and track. Each seed loads
/// once per sign-in. A change shows at once and goes back if the server says no. Everything here runs on the UI
/// thread, which owns the dictionaries (no locks).
/// </summary>
public sealed partial class ShellViewModel
{
    private sealed record RatingKey(Guid? SeedTrackId, Guid? PlaylistId, Guid TrackId);

    private readonly Dictionary<RatingKey, TrackRatingValue> _ratings = [];
    /// <summary>Seeds whose ratings were asked for (seed track or playlist id).</summary>
    private readonly HashSet<(Guid?, Guid?)> _ratingsLoaded = [];
    /// <summary>Bumped on sign-in and sign-out, so a load that comes back for the user before is dropped.</summary>
    private int _ratingsVersion;

    private static RatingKey RatingKeyOf(Guid trackId, RateContext c) => new(c.SeedTrackId, c.PlaylistId, trackId);

    /// <summary>A track's rating for one seed, or null.</summary>
    public TrackRatingValue? RatingFor(Guid trackId, RateContext c) => _ratings.TryGetValue(RatingKeyOf(trackId, c), out var r) ? r : null;

    private void ClearRatings()
    {
        _ratings.Clear();
        _ratingsLoaded.Clear();
        _ratingsVersion++;
        NowPlaying.RatingChanged();
    }

    /// <summary>Loads one seed's ratings once. Ratings made here meanwhile win over the loaded ones.</summary>
    public async Task LoadRatings(RateContext c)
    {
        if (Api is not { } api || Offline || !_ratingsLoaded.Add((c.SeedTrackId, c.PlaylistId))) return;
        var version = _ratingsVersion;
        try
        {
            var list = await api.TrackRatings(c.SeedTrackId, c.PlaylistId);
            if (version != _ratingsVersion) return;
            foreach (var r in list) _ratings.TryAdd(RatingKeyOf(r.Track.Id, c), r.Rating);
            NowPlaying.RatingChanged();
        }
        catch (CoralApiException e)
        {
            if (version == _ratingsVersion) _ratingsLoaded.Remove((c.SeedTrackId, c.PlaylistId));
            Console.Error.WriteLine($"[Coral] ratings: {e.Message}");
        }
    }

    /// <summary>A More like this row's menu: Like and Dislike open the recommend group. The chosen one is filled.</summary>
    private IEnumerable<MenuEntry> RateEntries(SimpleTrackDto t, RateContext c)
    {
        var rating = RatingFor(t.Id, c);
        yield return new MenuEntry("Like", Icons.ThumbUp, () => _ = RateRow(t, rating == TrackRatingValue.Up ? null : TrackRatingValue.Up, c))
            { Filled = rating == TrackRatingValue.Up, Wide = true, Greyed = Offline };
        yield return new MenuEntry("Dislike", Icons.ThumbDown, () => _ = RateRow(t, rating == TrackRatingValue.Down ? null : TrackRatingValue.Down, c))
            { Filled = rating == TrackRatingValue.Down, Wide = true, Greyed = Offline };
    }

    /// <summary>
    /// Saves a rating (null clears it): PUT or DELETE. It shows at once; if saving fails, the old rating comes back and
    /// the toast says so. Offline nothing is sent and the offline toast says why.
    /// </summary>
    public async Task<bool> SetRating(SimpleTrackDto t, TrackRatingValue? r, RateContext c)
    {
        if (Offline)
        {
            ShowOfflineRecommendations();
            return false;
        }
        if (Api is not { } api) return false;
        var key = RatingKeyOf(t.Id, c);
        var before = RatingFor(t.Id, c);
        Put(key, r);
        try
        {
            if (r is { } value)
                await api.RateTrack(t.Id, new SetTrackRatingDto { Rating = value, Source = c.Source, SeedTrackId = c.SeedTrackId, PlaylistId = c.PlaylistId });
            else
                await api.ClearTrackRating(t.Id, c.SeedTrackId, c.PlaylistId);
            return true;
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] rating: {e.Message}");
            Put(key, before);
            RatingFailed();
            return false;
        }
    }

    private void Put(RatingKey key, TrackRatingValue? r)
    {
        if (r is { } value) _ratings[key] = value;
        else _ratings.Remove(key);
        NowPlaying.RatingChanged();
    }

    /// <summary>Rates a row from its menu. The menu closes, so a toast with the track's cover says what changed.</summary>
    public async Task RateRow(SimpleTrackDto t, TrackRatingValue? r, RateContext c)
    {
        if (!await SetRating(t, r, c)) return;
        var text = r switch
        {
            TrackRatingValue.Up => $"Coral will recommend more tracks like {t.Title}",
            TrackRatingValue.Down => $"Coral will recommend fewer tracks like {t.Title}",
            _ => "Rating removed",
        };
        ShowToast(new ToastViewModel(AlbumArt(t.Album.Id), text, null));
    }

    /// <summary>Saving failed: the old rating is back.</summary>
    public void RatingFailed() => ShowToast(new ToastViewModel(null, "Can’t save your rating. Try again.", null));
}
