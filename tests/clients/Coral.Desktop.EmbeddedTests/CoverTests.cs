using Coral.Desktop.Api;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>A cover replaced, undone and removed through the app's client, in real files of the built-in server.</summary>
[Collection(nameof(OnThisComputer))]
public class CoverTests(FirstStart first)
{
    [Fact]
    public async Task ACoverIsReplacedUndoneAndRemoved()
    {
        var folder = Path.Combine(TestFolders.Music, "Cover change");
        var app = AppShell.Create();
        try
        {
            await app.Shell.Start();
            TagChangeTests.CopyAlbum(folder);
            var api = app.Shell.Api!;
            var id = Guid.Empty;
            await TagChangeTests.Until(async () => (id = (await api.AllAlbums()).FirstOrDefault(a => a.Name == "Before")?.Id ?? Guid.Empty) != Guid.Empty, "the new album");
            var file = Directory.GetFiles(folder)[0];
            var before = Pictures(file);
            Assert.True((await api.AlbumCover(id)).Folder);

            // The smallest PNG: one pixel
            var picture = Convert.FromBase64String("iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");
            var saved = await api.SaveAlbumCover(id, picture, CoverTarget.Files);
            Assert.Equal(Directory.GetFiles(folder).Length, saved.Saved);
            Assert.NotNull(saved.SaveId);
            Assert.Contains(Pictures(file), p => p.SequenceEqual(picture));
            Assert.NotNull((await api.Album(id)).Artworks);

            await api.UndoTags();
            Assert.Equal(before.Select(Convert.ToBase64String), Pictures(file).Select(Convert.ToBase64String));

            await api.SaveAlbumCover(id, null, CoverTarget.Coral);
            Assert.Null((await api.Album(id)).Artworks);
            Assert.Equal(before.Count, Pictures(file).Count);

            var refused = await Assert.ThrowsAsync<CoralApiException>(() => api.SaveAlbumCover(id, "notes"u8.ToArray(), CoverTarget.Files));
            Assert.Equal("This file is not a picture.", refused.Message);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            // The other tests expect the library as it was.
            await TagChangeTests.Until(async () => (await app.Shell.Api!.AllAlbums()).Count == first.Albums.Count, "the library as it was");
            await app.Close();
        }
    }

    private static List<byte[]> Pictures(string file) => new ATL.Track(file).EmbeddedPictures.Select(p => p.PictureData).ToList();
}
