using CommunityToolkit.Mvvm.ComponentModel;

namespace Coral.Desktop.ViewModels;

/// <summary>What is in the hand while tracks are dragged to a playlist: the cover and the title, or "4 tracks".</summary>
public sealed record DraggedTracks(string Text, Uri? Cover);

/// <summary>Dragging tracks onto a playlist in the sidebar (web: state/trackDrag.ts).</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The tracks in the hand; null when nothing is dragged.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(DropBlocked))] private DraggedTracks? _dragged;

    /// <summary>Offline no playlist takes the dragged tracks.</summary>
    public bool DropBlocked => Dragged is not null && Offline;

    /// <summary>The rail's list of playlists: open once tracks are dragged over its Playlists item.</summary>
    [ObservableProperty] private bool _railPlaylistsOpen;
}
