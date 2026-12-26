using CommunityToolkit.Mvvm.ComponentModel;

namespace Coral.Desktop.ViewModels;

/// <summary>Files that come from the server while their tracks are dragged to another app: what the chip outside the window shows.</summary>
/// <param name="text">The track's title, or "4 tracks".</param>
/// <param name="count">How many files come.</param>
public sealed partial class DragFetch(string text, Uri? cover, int count) : ObservableObject
{
    public string Text { get; } = text;
    public Uri? Cover { get; } = cover;
    public string Status { get; } = count == 1 ? "Getting file" : $"Getting {count} files";

    /// <summary>All the files together, 0 to 1.</summary>
    [ObservableProperty] private double _fraction;
}
