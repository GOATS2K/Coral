using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

[Collection(nameof(Snapshots))]
public class PlaylistRowsTests
{
    [AvaloniaFact]
    public async Task APlaylistFillsATallWindow()
    {
        var api = Make.Api();
        var id = Guid.NewGuid();
        api.Playlist(id, Arg.Any<CancellationToken>()).Returns(new PlaylistDto
        {
            Id = id, Name = "Road trip", Description = "", TrackCount = 16, DurationInSeconds = 3200, Artworks = [], CreatedAt = default, UpdatedAt = default,
            Tracks = Enumerable.Range(0, 16).Select(i => new PlaylistTrackDto { Id = Guid.NewGuid(), Position = i, AddedAt = default, Track = Make.Track($"Track {i + 1}") }).ToList(),
        });
        api.RecommendationsForPlaylist(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(Enumerable.Range(1, 10).Select(i => Make.Track($"Like {i}")).ToList()));
        var ui = await ViewShell.Create(api, name: "playlist-rows");
        var window = ui.Window(1440, 1150);
        try
        {
            ui.Shell.Navigate(new PlaylistPageViewModel(ui.Shell, id, "Road trip"));
            // Well above the window's end
            await ServerModeViewTests.Pump(() => Shown("Track 12"), TimeSpan.FromSeconds(5));
            Assert.True(Shown("Track 12"));
        }
        finally { window.Close(); }

        bool Shown(string title) => window.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.DataContext is TrackRowViewModel row && row.Title == title);
    }
}
