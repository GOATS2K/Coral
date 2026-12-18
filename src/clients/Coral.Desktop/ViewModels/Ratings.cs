using Coral.Desktop.Api;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>What a track was recommended from: a seed track (More like this, autoplay, radio) or a playlist.</summary>
public sealed record RateContext(TrackRatingSource Source, Guid? SeedTrackId = null, Guid? PlaylistId = null);

/// <summary>
/// Like and Dislike (plan 323). Design stub: ratings stay on this computer until the plan is approved; the API calls,
/// loading per seed and Play on come after that.
/// </summary>
public sealed partial class ShellViewModel
{
    private sealed record RatingKey(Guid? SeedTrackId, Guid? PlaylistId, Guid TrackId);

    private readonly Dictionary<RatingKey, TrackRatingValue> _ratings = [];

    private static RatingKey RatingKeyOf(Guid trackId, RateContext c) => new(c.SeedTrackId, c.PlaylistId, trackId);

    /// <summary>A track's rating for one seed, or null.</summary>
    public TrackRatingValue? RatingFor(Guid trackId, RateContext c) => _ratings.TryGetValue(RatingKeyOf(trackId, c), out var r) ? r : null;

    /// <summary>A More like this row's menu: Like and Dislike open the recommend group. The chosen one is filled.</summary>
    private IEnumerable<MenuEntry> RateEntries(SimpleTrackDto t, RateContext c)
    {
        var rating = RatingFor(t.Id, c);
        yield return new MenuEntry("Like", Icons.ThumbUp, () => _ = RateRow(t, rating == TrackRatingValue.Up ? null : TrackRatingValue.Up, c))
            { Filled = rating == TrackRatingValue.Up, Wide = true, Greyed = Offline };
        yield return new MenuEntry("Dislike", Icons.ThumbDown, () => _ = RateRow(t, rating == TrackRatingValue.Down ? null : TrackRatingValue.Down, c))
            { Filled = rating == TrackRatingValue.Down, Wide = true, Greyed = Offline };
    }

    /// <summary>Saves a rating (null clears it).</summary>
    public Task<bool> SetRating(SimpleTrackDto t, TrackRatingValue? r, RateContext c)
    {
        if (Offline)
        {
            ShowOfflineRecommendations();
            return Task.FromResult(false);
        }
        if (r is { } value) _ratings[RatingKeyOf(t.Id, c)] = value;
        else _ratings.Remove(RatingKeyOf(t.Id, c));
        return Task.FromResult(true);
    }

    /// <summary>Rates a row from its menu. The menu closes, so a toast with the cover says what changed.</summary>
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
