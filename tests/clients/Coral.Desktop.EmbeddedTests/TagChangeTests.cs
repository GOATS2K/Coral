using Coral.Desktop.ViewModels;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// Tags changed in another program: the server's file watcher reads the files again, and the open album shows them. The
/// analysis model never downloads here, so the scan never completes: the page must not wait for the analysis.
/// </summary>
[Collection(nameof(OnThisComputer))]
public class TagChangeTests(FirstStart first)
{
    [Fact]
    public async Task TheOpenAlbumShowsNewTags()
    {
        var folder = Path.Combine(TestFolders.Music, "Tag change");
        var app = AppShell.Create();
        var shell = app.Shell;
        try
        {
            await shell.Start();
            CopyAlbum(folder);
            var api = shell.Api!;
            var id = Guid.Empty;
            await Until(async () => (id = (await api.AllAlbums()).FirstOrDefault(a => a.Name == "Before")?.Id ?? Guid.Empty) != Guid.Empty, "the new album");
            shell.OpenAlbum(id);
            var page = Assert.IsType<AlbumPageViewModel>(shell.CurrentPage);
            await AppShell.Until(() => page.Tracks.Count > 0, "the album page");

            var clock = System.Diagnostics.Stopwatch.StartNew();
            Tag(Directory.GetFiles(folder)[0], t => t.Title = "A corrected title");
            await AppShell.Until(() => page.Tracks.Any(t => t.Title == "A corrected title"), "the new title on the open page");
            Console.WriteLine($"New title after {clock.Elapsed.TotalSeconds:0.0} s");

            // A new album name makes it another album on the server; the page follows its tracks.
            foreach (var file in Directory.GetFiles(folder)) Tag(file, t => t.Album = "After");
            await AppShell.Until(() => page.Title == "After", "the new album name on the open page");
            Assert.Same(page, shell.CurrentPage);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            // The other tests expect the library as it was.
            await Until(async () => (await shell.Api!.AllAlbums()).Count == first.Albums.Count, "the library as it was");
            await app.Close();
        }
    }

    internal static void CopyAlbum(string folder)
    {
        var source = Directory.GetDirectories(TestFolders.Content, "Neptune - Discovery*")[0];
        var scratch = TestFolders.New("tags");
        foreach (var file in Directory.GetFiles(source, "*.flac"))
        {
            var copy = Path.Combine(scratch, Path.GetFileName(file));
            File.Copy(file, copy);
            Tag(copy, t => t.Album = "Before");
        }
        Directory.CreateDirectory(folder);
        foreach (var file in Directory.GetFiles(scratch)) File.Copy(file, Path.Combine(folder, Path.GetFileName(file)));
    }

    private static void Tag(string file, Action<ATL.Track> change)
    {
        var track = new ATL.Track(file);
        change(track);
        if (!track.Save()) throw new IOException($"Couldn't write the tags of {file}");
    }

    internal static async Task Until(Func<Task<bool>> done, string what)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (!await done())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited a minute for {what}");
            await Task.Delay(200);
        }
    }
}
