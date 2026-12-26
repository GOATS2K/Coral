using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>Tag to filename through the app's editor, on real files of the built-in server.</summary>
[Collection(nameof(OnThisComputer))]
public class FileNameTests(FirstStart first)
{
    [Fact]
    public async Task FilesGetTheNamesShownAndUndoGivesTheOldOnesBack()
    {
        var folder = Path.Combine(TestFolders.Music, "Name change");
        var app = AppShell.Create();
        var shell = app.Shell;
        try
        {
            await shell.Start();
            TagChangeTests.CopyAlbum(folder);
            var api = shell.Api!;
            var id = Guid.Empty;
            await TagChangeTests.Until(async () => (id = (await api.AllAlbums()).FirstOrDefault(a => a.Name == "Before")?.Id ?? Guid.Empty) != Guid.Empty, "the new album");
            string[] OnDisk() => [.. Directory.GetFiles(folder).Select(f => Path.GetFileName(f)!).Order(StringComparer.Ordinal)];
            var before = OnDisk();
            var tracks = (await api.Album(id)).Tracks;

            await shell.OpenTagEditor(() => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([.. tracks]), "Before", null);
            var editor = Assert.IsType<TagEditorDialog>(shell.Modal);
            editor.ToggleRenameCommand.Execute(null);
            editor.RenameTemplate = "New {track}. {title}";
            await AppShell.Until(() => editor.RenameCommand.CanExecute(null), "the server's check");
            var shown = editor.NewNames.Select(n => n.Name).Order(StringComparer.Ordinal).ToArray();
            Assert.All(shown, n => Assert.StartsWith("New ", n));
            await editor.RenameCommand.ExecuteAsync(null);

            Assert.Equal(shown, OnDisk());
            Assert.Equal(shown, (await api.ReadTags(tracks.Select(t => t.Id).ToList())).Select(t => t.FileName).Order(StringComparer.Ordinal));
            Assert.Null(shell.Modal);
            Assert.Equal($"Renamed {shown.Length} files.", shell.Toast?.Text);
            Assert.Equal(tracks.Select(t => t.Id), (await api.Album(id)).Tracks.Select(t => t.Id));

            await shell.UndoToastCommand.ExecuteAsync(null);
            Assert.Equal(before, OnDisk());
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            // The other tests expect the library as it was.
            await TagChangeTests.Until(async () => (await shell.Api!.AllAlbums()).Count == first.Albums.Count, "the library as it was");
            await app.Close();
        }
    }
}
