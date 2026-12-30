using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Coral.Database;
using Coral.Dto.Models;
using Coral.Services.Sharing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Coral.Api.EmbeddedTests;

/// <summary>What a link to an album gives someone without an account, and when it stops.</summary>
[Collection(nameof(Embedded))]
public class SharedLinkTests
{
    private sealed record Shared(CoralApi Admin, HttpClient Visitor, SharedLinkDto Link, string Path) : IDisposable
    {
        public void Dispose()
        {
            Admin.Dispose();
            Visitor.Dispose();
        }

        public async Task<HttpStatusCode> Status(string path)
        {
            using var response = await Visitor.GetAsync(path);
            return response.StatusCode;
        }

        public Task Change(bool downloads, int? days) =>
            Admin.Http.PutAsJsonAsync($"api/shared-links/{Link.Id}", new ChangeSharedLinkRequest(downloads, days));
    }

    /// <summary>An album with a cover, shared, and a visitor with no sign-in.</summary>
    private static async Task<Shared> Share(EmbeddedCoral coral, bool downloads = false, string album = "Moons")
    {
        var admin = LibraryFixture.Api(coral);
        admin.SignedInAs(await coral.SignInOwner(CoralApi.Desktop));
        var albums = await admin.Get<List<SimpleAlbumDto>>("api/albums/all");
        var id = albums.First(a => a.Name == album && a.TrackCount > 1).Id;
        var link = await admin.Post<SharedLinkDto>("api/shared-links", new CreateSharedLinkRequest(id, downloads, null));
        var visitor = new HttpClient(coral.Handler, disposeHandler: false) { BaseAddress = coral.BaseAddress };
        return new Shared(admin, visitor, link, $"api/shared/{link.Token}");
    }

    private static Task<T> Get<T>(HttpClient http, string path) => http.GetFromJsonAsync<T>(path, CoralApi.Json)!;

    [Fact]
    public async Task ALink_GivesTheAlbumAndItsAudio_AndNothingElse()
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral);
        using var other = await Share(coral, album: "Rings");
        var plays = await Plays(coral);

        var text = await shared.Visitor.GetStringAsync(shared.Path);
        var album = await Get<SharedAlbumDto>(shared.Visitor, shared.Path);
        Assert.Equal("Moons", album.Name);
        Assert.Equal(HttpStatusCode.OK, await shared.Status(album.Artworks!.Medium));
        var stream = await Get<StreamDto>(shared.Visitor, $"{shared.Path}/tracks/{album.Tracks[0].Key}/stream?codecs=flac");
        var playlist = await shared.Visitor.GetStringAsync(stream.Link);
        Assert.Contains("#EXTINF", playlist);

        // No id of Coral's: with a cover's or a stream's own id, the addresses the apps use would go on after Disable
        var ids = await Ids(coral);
        foreach (var answer in new[] { text, JsonSerializer.Serialize(stream), playlist })
            Assert.DoesNotContain(ids, id => answer.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase));
        Assert.Null(stream.TranscodeId);
        Assert.Equal(HttpStatusCode.NotFound, await shared.Status($"api/stream/hls/{stream.Link.Split('/')[^2]}/playlist.m3u8"));

        // A key or a stream of one link is of no use in another
        Assert.Equal(HttpStatusCode.NotFound, await other.Status($"{other.Path}/tracks/{album.Tracks[0].Key}/stream"));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(stream.Link.Replace(shared.Link.Token, other.Link.Token)));
        Assert.Equal(HttpStatusCode.NotFound, await shared.Status($"{shared.Path}/tracks/{shared.Link.Album.Id}/stream"));
        // A signed file link would live for a day
        Assert.Equal(HttpStatusCode.BadRequest, await shared.Status($"{shared.Path}/tracks/{album.Tracks[0].Key}/stream?delivery=original"));
        Assert.Equal(HttpStatusCode.NotFound, await shared.Status($"{shared.Path}/file"));
        Assert.Equal(HttpStatusCode.NotFound, await shared.Status($"{shared.Path}/tracks/{album.Tracks[0].Key}/file"));

        using var page = await shared.Visitor.GetAsync(shared.Path);
        Assert.Equal("noindex, nofollow", Assert.Single(page.Headers.GetValues("X-Robots-Tag")));
        Assert.Equal(plays, await Plays(coral));
    }

    [Fact]
    public async Task ADisabledLink_StopsAtOnce_AndUndoBringsItBack()
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral, downloads: true);
        var album = await Get<SharedAlbumDto>(shared.Visitor, shared.Path);
        var key = album.Tracks[0].Key;
        var stream = await Get<StreamDto>(shared.Visitor, $"{shared.Path}/tracks/{key}/stream?codecs=flac");
        string[] all = [shared.Path, album.Artworks!.Medium, $"{shared.Path}/tracks/{key}/stream", stream.Link,
            $"{shared.Path}/tracks/{key}/file", $"{shared.Path}/file"];
        foreach (var path in all)
            Assert.Equal(HttpStatusCode.OK, await shared.Status(path));
        // As a request that is running takes it
        var running = coral.App.Services.GetRequiredService<SharedLinkCutoff>().For(shared.Link.Token, download: true);

        (await shared.Admin.Http.DeleteAsync($"api/shared-links/{shared.Link.Id}")).EnsureSuccessStatusCode();

        Assert.True(running.IsCancellationRequested);
        foreach (var path in all)
            Assert.Equal(HttpStatusCode.NotFound, await shared.Status(path));
        Assert.DoesNotContain(await shared.Admin.Get<List<SharedLinkDto>>("api/shared-links"), l => l.Id == shared.Link.Id);

        (await shared.Admin.Http.PostAsync($"api/shared-links/{shared.Link.Id}/restore", null)).EnsureSuccessStatusCode();
        foreach (var path in all)
            Assert.Equal(HttpStatusCode.OK, await shared.Status(path));

        // Past its end it answers as a disabled one
        await shared.Change(downloads: true, days: 7);
        await using (var scope = coral.App.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CoralDbContext>().SharedLinks.Where(l => l.Id == shared.Link.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.EndsAt, DateTime.UtcNow.AddSeconds(-1)));
        foreach (var path in all)
            Assert.Equal(HttpStatusCode.NotFound, await shared.Status(path));
    }

    [Fact]
    public async Task Downloads_GiveTheStoredFiles()
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral, downloads: true);
        await shared.Change(downloads: true, days: null);
        var album = await Get<SharedAlbumDto>(shared.Visitor, shared.Path);

        using var file = await shared.Visitor.GetAsync($"{shared.Path}/tracks/{album.Tracks[0].Key}/file");
        var name = file.Content.Headers.ContentDisposition!.FileNameStar!;
        var stored = Directory.EnumerateFiles(TestFolders.Music, name, SearchOption.AllDirectories).Select(File.ReadAllBytes).ToList();
        Assert.Contains(await file.Content.ReadAsByteArrayAsync(), stored);

        using var zip = new ZipArchive(new MemoryStream(await shared.Visitor.GetByteArrayAsync($"{shared.Path}/file")));
        Assert.Equal(album.Tracks.Count, zip.Entries.Count);
        using var entry = new MemoryStream();
        await zip.Entries.Single(e => e.Name == name).Open().CopyToAsync(entry);
        Assert.Contains(entry.ToArray(), stored);
    }

    private static async Task<int> Plays(EmbeddedCoral coral)
    {
        await using var scope = coral.App.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CoralDbContext>().TrackPlays.CountAsync();
    }

    private static async Task<List<Guid>> Ids(EmbeddedCoral coral)
    {
        await using var scope = coral.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        return [.. await db.Albums.Select(a => a.Id).ToListAsync(), .. await db.Tracks.Select(t => t.Id).ToListAsync(),
            .. await db.Artworks.Select(a => a.Id).ToListAsync(), .. await db.Artists.Select(a => a.Id).ToListAsync(),
            .. await db.Genres.Select(g => g.Id).ToListAsync(), .. await db.SharedLinks.Select(l => l.Id).ToListAsync()];
    }
}
