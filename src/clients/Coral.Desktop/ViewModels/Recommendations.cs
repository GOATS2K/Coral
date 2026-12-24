using System.Net;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>Tracks hidden from recommendations ("Don’t recommend this track").</summary>
public sealed partial class ShellViewModel
{
    private readonly HashSet<Guid> _excluded = [];

    /// <summary>Settings › Hidden from recommendations: the count, or nothing when none are hidden.</summary>
    public string ExcludedCount => _excluded.Count > 0 ? _excluded.Count.ToString("N0") : "";

    public bool IsExcluded(Guid trackId) => _excluded.Contains(trackId);

    /// <summary>After sign-in: the user's hidden tracks. A failure is logged and leaves the set empty (as the web).</summary>
    public async Task LoadExcludedTracks()
    {
        if (Api is not { } api) return;
        try
        {
            var list = await api.ExcludedTracks();
            _excluded.Clear();
            foreach (var e in list) _excluded.Add(e.Track.Id);
            OnPropertyChanged(nameof(ExcludedCount));
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] excluded tracks: {e.Message}");
        }
    }

    private void ClearExcluded()
    {
        _excluded.Clear();
        OnPropertyChanged(nameof(ExcludedCount));
    }

    private void Mark(Guid trackId, bool hidden)
    {
        if (hidden) _excluded.Add(trackId);
        else _excluded.Remove(trackId);
        OnPropertyChanged(nameof(ExcludedCount));
    }

    /// <summary>The track menu's last group: hide, or recommend again on a hidden track. Greyed offline.</summary>
    private MenuEntry RecommendEntry(SimpleTrackDto t)
    {
        var entry = IsExcluded(t.Id)
            ? new MenuEntry("Recommend this track again", Icons.Sparkle, () => RecommendAgain(t).Forget())
            : new MenuEntry("Don’t recommend this track", Icons.NoRecommend, () => HideFromRecommendations(t).Forget());
        return entry with { Wide = true, Greyed = Offline };
    }

    /// <summary>"Don’t recommend this track", then the toast with Undo.</summary>
    public async Task HideFromRecommendations(SimpleTrackDto t, Uri? cover = null)
    {
        if (Offline)
        {
            ShowOfflineRecommendations();
            return;
        }
        if (!await Exclude(t)) return;
        ShowToast(new ToastViewModel(cover ?? AlbumArt(t.Album.Id), "Hidden from recommendations", async () => await Include(t)));
    }

    /// <summary>"Recommend this track again" (menu) or "Recommend again" (Settings), then the toast with Undo.</summary>
    /// <param name="undone">Runs once Undo has hidden it again (the Settings list puts the row back).</param>
    public async Task<bool> RecommendAgain(SimpleTrackDto t, Uri? cover = null, Action? undone = null)
    {
        if (Offline)
        {
            ShowOfflineRecommendations();
            return false;
        }
        if (!await Include(t)) return false;
        ShowToast(new ToastViewModel(cover ?? AlbumArt(t.Album.Id), "Recommended again", async () =>
        {
            if (await Exclude(t)) undone?.Invoke();
        }));
        return true;
    }

    /// <summary>Hides it on the server, then takes it out of More like this and the unplayed autoplay items.</summary>
    private async Task<bool> Exclude(SimpleTrackDto t)
    {
        var ok = false;
        await Guarded(async () =>
        {
            await Api!.ExcludeTrack(t.Id);
            ok = true;
        });
        if (!ok) return false;
        Mark(t.Id, true);
        Player.DropRecommendation(t.Id);
        if (CurrentPage is PlaylistPageViewModel p) p.DropRecommendation(t.Id);
        return true;
    }

    private async Task<bool> Include(SimpleTrackDto t)
    {
        var ok = false;
        await Guarded(async () =>
        {
            try
            {
                await Api!.IncludeTrack(t.Id);
            }
            catch (CoralApiException e) when (e.Status == HttpStatusCode.NotFound)
            {
                // Already not hidden (another device, or Undo after a refresh): only this computer's set was stale.
                Console.Error.WriteLine($"[Coral] {t.Id} was not hidden: {e.Message}");
            }
            ok = true;
        });
        if (ok) Mark(t.Id, false);
        return ok;
    }
}
