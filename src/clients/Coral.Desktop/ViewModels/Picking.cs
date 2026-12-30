using System.Collections;
using Avalonia.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// Picking track rows, as on Finder and Explorer (web: lib/picking.ts): Ctrl/⌘-click or Ctrl/⌘+Space adds or removes a
/// row, Shift-click picks the range from the last picked row in the list's order, Esc clears. Picking never plays; a plain
/// click clears the pick. A pick lives in one list (the rows an ItemsControl shows); picking in another list clears it.
/// Queue rows (the Queue page, Up next) are never picked.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>Play next and Add to queue take at most this many picked tracks.</summary>
    public const int MaxQueued = 500;

    /// <summary>The key held to pick one row: ⌘ on macOS, Ctrl elsewhere.</summary>
    public static KeyModifiers PickModifier => Views.Chrome.Mac ? KeyModifiers.Meta : KeyModifiers.Control;

    /// <summary>The list the pick is in (an ItemsControl's ItemsSource), and the row a Shift range starts from.</summary>
    private IEnumerable? _pickSource;
    private TrackRowViewModel? _pickAnchor;

    public static bool CanPick(TrackRowViewModel row) => row.QueueId is null && !row.Gone;

    /// <summary>The list's track rows, in its order.</summary>
    private static List<TrackRowViewModel> RowsOf(IEnumerable? source) => source?.OfType<TrackRowViewModel>().ToList() ?? [];

    /// <summary>The picked rows, in their list's order.</summary>
    public IReadOnlyList<TrackRowViewModel> PickedRows => RowsOf(_pickSource).Where(r => r.Picked).ToList();

    /// <summary>
    /// A click on a row in <paramref name="source"/> with <paramref name="modifiers"/> held. True when it picked (the row
    /// does nothing else); false for a plain click, which clears the pick, and for a row that can't be picked.
    /// </summary>
    public bool PickClick(TrackRowViewModel row, IEnumerable? source, KeyModifiers modifiers)
    {
        var rows = RowsOf(source);
        var shift = modifiers.HasFlag(KeyModifiers.Shift);
        var toggle = modifiers.HasFlag(PickModifier);
        if (!CanPick(row) || !rows.Contains(row) || !shift && !toggle)
        {
            ClearPick();
            return false;
        }
        if (!ReferenceEquals(source, _pickSource)) ClearPick();
        _pickSource = source;
        if (shift)
        {
            // No anchor yet (or it left the list): the clicked row starts the range.
            if (_pickAnchor is null || !rows.Contains(_pickAnchor)) _pickAnchor = row;
            var from = rows.IndexOf(_pickAnchor);
            var to = rows.IndexOf(row);
            var low = Math.Min(from, to);
            var high = Math.Max(from, to);
            for (var i = 0; i < rows.Count; i++) rows[i].Picked = i >= low && i <= high && CanPick(rows[i]);
            return true;
        }
        // A row whose page hasn't loaded has no track to add or remove: only a Shift range takes it in
        if (row.Track.Id == Guid.Empty) return true;
        row.Picked = !row.Picked;
        _pickAnchor = row;
        return true;
    }

    /// <summary>Clears the pick; true when there was one (Esc is then taken).</summary>
    public bool ClearPick()
    {
        var had = false;
        foreach (var row in RowsOf(_pickSource).Where(r => r.Picked))
        {
            row.Picked = false;
            had = true;
        }
        _pickSource = null;
        _pickAnchor = null;
        return had;
    }

    /// <summary>What a drag of the row takes along: every picked track when the row is one of them, else its own.</summary>
    public async Task<IReadOnlyList<SimpleTrackDto>> TracksToDrag(TrackRowViewModel row)
    {
        if (!row.Picked) return [row.Track];
        var picked = PickedRows;
        // As RowMenu: rows of the Tracks page that aren't loaded count too
        return picked.Any(r => r.Track.Id == Guid.Empty) && CurrentPage is TracksPageViewModel tracks
            ? await tracks.PickedTracks(picked.Select(r => r.Index).ToList(), null)
            : picked.Select(r => r.Track).ToList();
    }

    /// <summary>A row's menu: the pick's when the row is one of two or more picked rows; otherwise the pick clears.</summary>
    private IReadOnlyList<MenuEntry> RowMenu(TrackRowViewModel row)
    {
        if (row.Picked && PickedRows is { Count: > 1 } picked)
        {
            // The Tracks page has a row for every track; rows not loaded yet count too, by their place in the list
            if (picked.Any(r => r.Track.Id == Guid.Empty) && CurrentPage is TracksPageViewModel tracks && ReferenceEquals(_pickSource, tracks.Tracks))
            {
                var indexes = picked.Select(r => r.Index).ToList();
                return PickMenu(indexes.Count, all => tracks.PickedTracks(indexes, all ? null : MaxQueued), AlbumArt(row.Track.Album.Id));
            }
            return PickMenu(picked.Select(r => r.Track).ToList());
        }
        ClearPick();
        return row.Target is { } target ? TrackMenu(target) : GoneMenu(row);
    }

    /// <summary>A greyed row's menu: it can only leave the list.</summary>
    private IReadOnlyList<MenuEntry> GoneMenu(TrackRowViewModel row) => row is { PlaylistId: { } list, PlaylistTrackId: { } entry }
        ? [new("Remove from playlist", Icons.Trash, () => RemoveFromPlaylist(list, entry).Forget()) { Destructive = true }]
        : [new("Remove from favourites", Icons.Heart, () => SetFavourite(FavouriteKind.Track, row.Track.Id, false).Forget()) { Filled = true }];

    /// <summary>The pick's menu: an "N tracks" header, Play next, Add to queue, Add to playlist ›, then for admins Edit tags.</summary>
    public IReadOnlyList<MenuEntry> PickMenu(IReadOnlyList<SimpleTrackDto> tracks) =>
        PickMenu(tracks.Count, _ => Task.FromResult(tracks), AlbumArt(tracks[0].Album.Id));

    /// <param name="count">How many tracks the pick has, also rows not loaded.</param>
    /// <param name="load">The picked tracks: all of them (true), or the first 500 for the queue (false).</param>
    private IReadOnlyList<MenuEntry> PickMenu(int count, Func<bool, Task<IReadOnlyList<SimpleTrackDto>>> load, Uri? cover)
    {
        List<MenuEntry> menu =
        [
            MenuEntry.Header($"{count} tracks"),
            new("Play next", Icons.PlayNext, () => QueuePick(count, load, next: true, cover).Forget()),
            new("Add to queue", Icons.AddToQueue, () => QueuePick(count, load, next: false, cover).Forget()),
            new("Add to playlist", Icons.AddToPlaylist) { Children = PlaylistChoices(() => load(true)) },
            ConvertEntry(() => load(true)),
        ];
        if (EditTagsEntry(() => load(true), null, null) is { } edit) menu.AddRange([MenuEntry.Separator, edit]);
        return menu;
    }

    /// <summary>Play next / Add to queue for a pick: the first 500 tracks, and the toast says so when there were more.</summary>
    private Task QueuePick(int count, Func<bool, Task<IReadOnlyList<SimpleTrackDto>>> load, bool next, Uri? cover) => Guarded(async () =>
    {
        var queued = (await load(false)).Take(MaxQueued).ToList();
        if (queued.Count == 0) return;
        QueueTracks(queued, next, cover, text: count > queued.Count ? $"Added the first {MaxQueued} tracks." : null);
    });
}
