using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>Show in Explorer with the built-in server: the path comes from it in process, and it is the real file.</summary>
[Collection(nameof(OnThisComputer))]
public class ShowInExplorerTests(FirstStart first)
{
    [Fact]
    public async Task AnAlbumShowsItsFirstTracksFile()
    {
        var app = AppShell.Create();
        var shell = app.Shell;
        var shown = new List<string>();
        FileReveal.Override = path =>
        {
            shown.Add(path);
            return Task.FromResult(true);
        };
        try
        {
            await shell.Start();
            Assert.True(shell.CanShowFiles);
            var album = first.Albums[0];
            var menu = shell.AlbumMenu(new AlbumTarget(album.Id, album.Name, album.Artists, album.Artworks));
            Assert.Contains(menu, m => m.Label == FileReveal.MenuLabel);

            await shell.ShowAlbumFile(album.Id, null);

            var firstTrack = ShellViewModel.SortedAlbumTracks(await shell.Api!.Album(album.Id))[0];
            var path = Assert.Single(shown);
            Assert.True(File.Exists(path), path);
            Assert.Equal(await app.Local.FileOf(firstTrack.Id), path);
            Assert.StartsWith(TestFolders.Music, path);
            Assert.Null(shell.Toast);
        }
        finally
        {
            FileReveal.Override = null;
            await app.Close();
        }
    }
}
