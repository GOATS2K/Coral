using System.Text;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// A mix from the offer to its tracklist, through the app and its built-in server: the API client, the hub's MixChanged, and
/// a file that goes away and comes back in another folder.
/// </summary>
[Collection(nameof(OnThisComputer))]
public class MixTests(FirstStart first)
{
    private const int Minutes = 31;

    [Fact]
    public async Task ATracklist_IsMadeEdited_AndStaysWithTheFile()
    {
        var folder = Path.Combine(TestFolders.Music, "Night Ferry");
        var app = AppShell.Create();
        var shell = app.Shell;
        try
        {
            await shell.Start();
            Directory.CreateDirectory(folder);
            WriteSilence(Path.Combine(folder, "night-ferry.wav"));
            var api = shell.Api!;
            var id = await Offered(api);

            await shell.LoadMixes();
            await shell.MakeTracklists([id]);
            var page = Assert.IsType<MixPageViewModel>(shell.CurrentPage);
            await AppShell.Until(() => page.Mix is not null, "the mix's page");

            // The test music has some tracks twice: one that is there once, so there is one right answer
            var track = (await api.AllTracks()).GroupBy(t => (t.ArtistLine() + t.Title).ToLowerInvariant()).First(g => g.Count() == 1).First();
            var read = await api.ReadTracklist(id, $"00:00 {track.ArtistLine()} - {track.Title}\n05:00 ID - ID\n10:00 Mira Holt - Two Rivers");
            Assert.Equal(track.Id, read.Tunes[0].Track?.Id);
            Assert.Equal(SaveResult.Saved, await shell.EditTunes(id, _ => read.Tunes.Select(t => t with { Id = Guid.NewGuid() }).ToList(), "Imported"));
            Assert.Equal(3, page.Tracklist.Rows.Count);

            // The search reads the file, and Windows deletes no file that is open
            await Until(async () => (await api.Mix(id)).State is MixState.Ready or MixState.Failed or MixState.SearchFailed, "the search to let the file go");

            // Another device changes it: the open page follows over the hub
            var now = await api.Mix(id);
            await api.SaveTunes(id, new MixTunesUpdateDto { Revision = now.Revision, Undo = false, Edited = true, Tunes = now.Tunes.Take(2).Select(t => new MixTuneUpdateDto
            {
                Id = t.Id, Start = t.Start, TrackId = t.Track?.Id, Artist = t.Artist, Title = t.Title, Maybe = false, Over = false, ByUser = true, Matches = [],
            }).ToList() });
            await AppShell.Until(() => page.Tracklist.Rows.Count == 2, "the other device's change");
            Assert.StartsWith("00:00 ", await api.TracklistText(id));

            // The file goes, a scan passes, and it comes back somewhere else: a new track, the same tracklist
            File.Delete(Path.Combine(folder, "night-ferry.wav"));
            await Until(async () => (await api.Mixes()).Mixes.Count == 0, "the track to go");
            Directory.CreateDirectory(Path.Combine(folder, "moved"));
            WriteSilence(Path.Combine(folder, "moved", "another name.wav"));
            await Until(async () => (await api.Mixes()).Mixes.Count == 1, "the tracklist to find its file");
            var moved = (await api.Mixes()).Mixes[0].TrackId;
            Assert.NotEqual(id, moved);
            Assert.Equal(track.Title, (await api.Mix(moved)).Tunes[0].Title);
        }
        finally
        {
            if (Directory.Exists(folder)) Directory.Delete(folder, recursive: true);
            // The other tests expect the library as it was
            await Until(async () => (await shell.Api!.AllAlbums()).Count == first.Albums.Count, "the library as it was");
            await app.Close();
        }
    }

    private static async Task<Guid> Offered(ICoralApi api)
    {
        var id = Guid.Empty;
        await Until(async () => (await api.Mixes()).Suggested is [var one] && (id = one) != Guid.Empty, "the offer");
        return id;
    }

    /// <summary>A WAV of silence: 8 kHz, 8 bit, mono.</summary>
    private static void WriteSilence(string path)
    {
        const int rate = 8000;
        var data = new byte[rate * 60 * Minutes];
        Array.Fill(data, (byte)128);
        using var file = new BinaryWriter(File.Create(path));
        file.Write(Encoding.ASCII.GetBytes("RIFF"));
        file.Write(36 + data.Length);
        file.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        file.Write(16);
        file.Write((short)1);
        file.Write((short)1);
        file.Write(rate);
        file.Write(rate);
        file.Write((short)1);
        file.Write((short)8);
        file.Write(Encoding.ASCII.GetBytes("data"));
        file.Write(data.Length);
        file.Write(data);
    }

    private static async Task Until(Func<Task<bool>> done, string what)
    {
        var deadline = DateTime.UtcNow.AddMinutes(1);
        while (!await done())
        {
            if (DateTime.UtcNow > deadline) throw new TimeoutException($"Waited a minute for {what}");
            await Task.Delay(200);
        }
    }
}
