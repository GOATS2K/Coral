using CommunityToolkit.Mvvm.ComponentModel;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>What is in the hand while tracks are dragged to a playlist: the cover and the title, or "4 tracks".</summary>
/// <param name="Tracks">The tracks in list order. Asked for when they are needed: the Tracks page may have to load them.</param>
/// <param name="Ids">The tracks' ids; empty ones for rows of the Tracks page that are not loaded. Null: one track, not named.</param>
public sealed record DraggedTracks(string Text, Uri? Cover, Func<Task<IReadOnlyList<SimpleTrackDto>>> Tracks, IReadOnlyList<Guid>? Ids = null)
{
    /// <summary>The playlist whose rows they are: its own page doesn't take them again.</summary>
    public Guid? From { get; init; }

    public int Count => Ids?.Count ?? 1;

    /// <summary>Whether both have the same tracks. Rows that are not loaded can be any track.</summary>
    public bool HasTracksOf(DraggedTracks other) =>
        Ids is not null && other.Ids is not null && !Ids.Contains(Guid.Empty) && Ids.SequenceEqual(other.Ids);
}

/// <summary>Dragging tracks onto a playlist in the sidebar (web: state/trackDrag.ts). The pointer's part, and the files for other apps, is Views/FileDrag.cs.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The tracks in the hand; null when nothing is dragged.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DropBlocked))] private DraggedTracks? _dragged;

    /// <summary>Offline no playlist takes the dragged tracks.</summary>
    public bool DropBlocked => Dragged is not null && Offline;

    /// <summary>The rail's list of playlists: open once tracks are dragged over its Playlists item.</summary>
    [ObservableProperty] private bool _railPlaylistsOpen;

    /// <summary>A row in the hand, with the whole pick when it is one of the picked rows.</summary>
    public DraggedTracks DragOf(TrackRowViewModel row)
    {
        List<Guid> ids = row.Picked ? PickedRows.Select(r => r.Track.Id).ToList() : [row.Track.Id];
        return new(ids.Count > 1 ? ModelExtensions.Count(ids.Count, "track") : row.Track.Title, AlbumArt(row.Track.Album.Id), () => TracksToDrag(row), ids)
        {
            From = row.PlaylistId,
        };
    }

    public DraggedTracks DragOf(SimpleTrackDto track) =>
        new(track.Title, AlbumArt(track.Album.Id), () => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([track]), [track.Id]);

    /// <summary>Whether the open playlist's page takes the dragged tracks.</summary>
    public bool PageTakes(DraggedTracks dragged) => !Offline && CurrentPage is PlaylistPageViewModel { ShowContent: true } page && page.Id != dragged.From;

    /// <summary>The tracks were let go on the open playlist's page, at this place of its list.</summary>
    public void DropOnPage(int position, DraggedTracks dragged)
    {
        if (PageTakes(dragged) && CurrentPage is PlaylistPageViewModel page) AddToPlaylist(page.Id, page.Title, dragged.Tracks, position).Forget();
    }

    /// <summary>The tracks were let go on a sidebar row: a playlist takes them. Favourites and Recently played (null) don't, and say so.</summary>
    public void DropOn(SidebarPlaylist? playlist, DraggedTracks dragged)
    {
        if (Offline) return; // the toast came when the pointer reached the row
        if (playlist is null) ShowToast(new ToastViewModel(dragged.Cover, "Tracks can only go to playlists.", null));
        else AddToPlaylist(playlist.Playlist.Id, playlist.Name, dragged.Tracks).Forget();
    }
}
