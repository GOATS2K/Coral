using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Coral.Configuration;
using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Auth;
using Coral.Dto.Models;
using Coral.Services.Sharing;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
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
        var stream = await Get<SharedStreamDto>(shared.Visitor, $"{shared.Path}/tracks/{album.Tracks[0].Key}/stream");
        var playlist = await shared.Visitor.GetStringAsync(stream.Link);
        Assert.Contains("#EXTINF", playlist);

        // No id of Coral's: with a cover's or a stream's own id, the addresses the apps use would go on after Disable
        var ids = await Ids(coral);
        foreach (var answer in new[] { text, JsonSerializer.Serialize(stream), playlist })
        {
            Assert.DoesNotContain(ids, id => answer.Contains(id.ToString(), StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(".flac", answer);
            Assert.DoesNotContain("signature=", answer);
        }

        // A key or a stream of one link is of no use in another
        Assert.Equal(HttpStatusCode.NotFound, await other.Status($"{other.Path}/tracks/{album.Tracks[0].Key}/stream"));
        Assert.Equal(HttpStatusCode.NotFound, await other.Status(stream.Link.Replace(shared.Link.Token, other.Link.Token)));
        Assert.Equal(HttpStatusCode.NotFound, await shared.Status($"{shared.Path}/tracks/{shared.Link.Album.Id}/stream"));

        using var page = await shared.Visitor.GetAsync(shared.Path);
        Assert.Equal("noindex, nofollow", Assert.Single(page.Headers.GetValues("X-Robots-Tag")));
        Assert.Equal(plays, await Plays(coral));
    }

    /// <summary>
    /// The files are FLAC. A link without downloads gives them as AAC, whatever a request asks for, also with what the
    /// visitor kept from when the link had downloads.
    /// </summary>
    [Fact]
    public async Task ALinkWithoutDownloads_NeverGivesLosslessAudio()
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral, downloads: true);
        var key = (await Get<SharedAlbumDto>(shared.Visitor, shared.Path)).Tracks[0].Key;
        var lossless = await Get<SharedStreamDto>(shared.Visitor, $"{shared.Path}/tracks/{key}/stream");
        Assert.Equal("flac", lossless.Codec);
        var before = await Audio(shared.Visitor, lossless.Link);
        Assert.True(IsFlac(before.Bytes));

        await shared.Change(downloads: false, days: null);

        var seen = new List<string>
        {
            $"{shared.Path}/tracks/{key}/file", $"{shared.Path}/tracks/{key}/file?quality=original", $"{shared.Path}/file",
            $"{shared.Path}/tracks/{key}/file?expires=99999999999&signature=x",
        };
        seen.AddRange(before.Links);
        // The API of the apps, with each id the visitor has seen
        foreach (var id in new[] { key.ToString(), shared.Link.Token, lossless.Link.Split('/')[^2] })
            seen.AddRange([$"api/stream/tracks/{id}", $"api/stream/tracks/{id}/file", $"api/stream/tracks/{id}/file?delivery=original&expires=99999999999&signature=x",
                $"api/stream/hls/{id}/playlist.m3u8", $"api/stream/hls/{id}/init.mp4", $"api/transcodes/{id}", $"api/convert/{id}/file?format=flac", $"api/artwork/{id}"]);
        foreach (var path in seen)
        {
            using var answer = await shared.Visitor.GetAsync(path);
            Assert.False(answer.IsSuccessStatusCode, $"{path} answered {(int)answer.StatusCode}");
            Assert.False(IsFlac(await answer.Content.ReadAsByteArrayAsync()), path);
        }

        foreach (var query in new[] { "", "?codecs=flac", "?quality=original", "?quality=lossless&codecs=flac,alac,pcm", "?delivery=original",
                     "?delivery=original&quality=original&codecs=flac", "?delivery=hls:fmp4&quality=original&codecs=flac", "?quality=aac:32", "?quality=nonsense" })
        {
            var stream = await Get<SharedStreamDto>(shared.Visitor, $"{shared.Path}/tracks/{key}/stream{query}");
            Assert.Equal("aac", stream.Codec);
            var audio = await Audio(shared.Visitor, stream.Link);
            Assert.False(IsFlac(audio.Bytes), query);
            Assert.True(audio.Bytes.AsSpan().IndexOf("mp4a"u8) >= 0, query);
        }
    }

    /// <summary>
    /// An album with an MP3, a FLAC and a file whose codec Coral has wrong or doesn't know: only the MP3 goes out as it is,
    /// and nothing that works for it works for the others.
    /// </summary>
    [Theory]
    [InlineData("alac", "m4a", "aac")] // An .m4a with ALAC that replaced one with AAC, before the scan
    [InlineData("adpcm_ima_wav", "wav", "adpcm_ima_wav")] // Not in DeliveryResolver.LosslessCodecs
    public async Task ALinkWithoutDownloads_ReadsTheFileItself(string encoder, string extension, string codecInDatabase)
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral, downloads: true, album: "Rings");
        var keys = (await Get<SharedAlbumDto>(shared.Visitor, shared.Path)).Tracks.Select(t => t.Key).ToList();
        await using var scope = coral.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var files = await db.Tracks.Where(t => t.AlbumId == shared.Link.Album.Id).OrderBy(t => t.SortIndex)
            .Select(t => new { t.AudioFile.Id, t.AudioFile.FilePath, t.AudioFile.Codec }).ToListAsync();
        var folder = TestFolders.New("codecs");
        try
        {
            await Replace(0, "libmp3lame", "mp3", "mp3");
            await Replace(1, encoder, extension, codecInDatabase);
            // One made while the link has downloads. No app can play a codec Coral doesn't know (422)
            using var before = await shared.Visitor.GetAsync($"{shared.Path}/tracks/{keys[1]}/stream?quality=lossless");
            var kept = before.IsSuccessStatusCode ? await before.Content.ReadFromJsonAsync<SharedStreamDto>(CoralApi.Json) : null;
            Assert.Equal(encoder == "alac" ? "alac" : null, kept?.Codec);
            await shared.Change(downloads: false, days: null);

            var mp3 = await Get<SharedStreamDto>(shared.Visitor, $"{shared.Path}/tracks/{keys[0]}/stream");
            Assert.Equal("mp3", mp3.Codec);
            Assert.Equal(HttpStatusCode.NotFound, await shared.Status($"{shared.Path}/tracks/{keys[0]}/file"));
            if (kept != null)
                Assert.Equal(HttpStatusCode.NotFound, await shared.Status(kept.Link));
            foreach (var key in keys.Skip(1))
                foreach (var query in new[] { "", "?delivery=hls:ts&codecs=mp3", $"?quality=original&codecs={encoder}", "?delivery=original" })
                {
                    var stream = await Get<SharedStreamDto>(shared.Visitor, $"{shared.Path}/tracks/{key}/stream{query}");
                    Assert.Equal("aac", stream.Codec);
                    var bytes = (await Audio(shared.Visitor, stream.Link)).Bytes;
                    Assert.True(bytes.AsSpan().IndexOf("mp4a"u8) >= 0);
                    Assert.True(bytes.AsSpan().IndexOf("alac"u8) < 0 && !IsFlac(bytes));
                }
        }
        finally
        {
            foreach (var file in files)
                await db.AudioFiles.Where(f => f.Id == file.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(f => f.FilePath, file.FilePath).SetProperty(f => f.Codec, file.Codec));
        }

        async Task Replace(int track, string to, string type, string codec)
        {
            var path = Path.Combine(folder, $"{track}.{type}");
            await CliWrap.Cli.Wrap("ffmpeg").WithArguments(["-v", "error", "-i", files[track].FilePath, "-map", "0:a:0", "-c:a", to, path]).ExecuteAsync();
            await db.AudioFiles.Where(f => f.Id == files[track].Id)
                .ExecuteUpdateAsync(set => set.SetProperty(f => f.FilePath, path).SetProperty(f => f.Codec, codec));
        }
    }

    private static bool IsFlac(byte[] bytes) => bytes.AsSpan().IndexOf("fLaC"u8) >= 0 || bytes.AsSpan().IndexOf("dfLa"u8) >= 0;

    private sealed record StreamFiles(List<string> Links, byte[] Bytes);

    /// <summary>All of a stream: its playlist, the start of its file and its segments.</summary>
    private static async Task<StreamFiles> Audio(HttpClient http, string link)
    {
        var folder = link[..(link.LastIndexOf('/') + 1)];
        string playlist;
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!(playlist = await http.GetStringAsync(link)).Contains("#EXT-X-ENDLIST"))
        {
            Assert.True(DateTime.UtcNow < deadline, "The stream has no end after 20 s");
            await Task.Delay(50);
        }
        var links = playlist.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && l[0] != '#').Append("init.mp4").Select(l => folder + l).ToList();
        var bytes = new List<byte>();
        foreach (var file in links)
            bytes.AddRange(await http.GetByteArrayAsync(file));
        return new StreamFiles([link, .. links], [.. bytes]);
    }

    /// <summary>A lossless album's AAC is made in advance for its link, and goes when no link needs it.</summary>
    [Fact]
    public async Task ALinksAudio_IsMadeInAdvance_AndDeletedAfterwards()
    {
        await using var coral = await LibraryFixture.Start();
        // The other tests' links
        await using (var scope = coral.App.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CoralDbContext>().SharedLinks.ExecuteDeleteAsync();
        using var shared = await Share(coral);
        var tracks = (await Get<SharedAlbumDto>(shared.Visitor, shared.Path)).Tracks.Count;
        await Until(() => Prepared() == tracks);

        await using (var scope = coral.App.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<CoralDbContext>().SharedLinks
                .ExecuteUpdateAsync(set => set.SetProperty(l => l.DisabledAt, DateTime.UtcNow - SharedAudio.UndoTime));
        coral.App.Services.GetRequiredService<SharedAudioSignal>().Changed();
        await Until(() => Prepared() == 0);

        static int Prepared() => Directory.GetFiles(Coral.Configuration.ApplicationConfiguration.TranscodeDirectory, "shared-*").Length;
        static async Task Until(Func<bool> done)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            while (!done())
            {
                Assert.True(DateTime.UtcNow < deadline, $"{Prepared()} files after 30 s");
                await Task.Delay(50);
            }
        }
    }

    /// <summary>What a chat app reads, which runs no JavaScript.</summary>
    [Fact]
    public async Task ThePage_HasAPreviewCard_OnlyWhileTheLinkWorks()
    {
        var web = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        Directory.CreateDirectory(web);
        await File.WriteAllTextAsync(Path.Combine(web, "index.html"), "<html><head><title>Coral</title></head></html>");
        try
        {
            await using var coral = await LibraryFixture.Start();
            using var shared = await Share(coral, album: "Rings");
            var page = $"share/{shared.Link.Token}";
            var artists = shared.Link.Album.Artists.Select(a => a.Name).ToList();

            var html = await shared.Visitor.GetStringAsync(page);
            var title = $"Rings by {string.Join(" &amp; ", artists)} &#xB7; Coral";
            Assert.Contains($"<title>{title}</title>", html);
            Assert.Contains($"<meta property=\"og:title\" content=\"{title}\" />", html);
            Assert.Contains("<meta property=\"og:site_name\" content=\"Coral\" />", html);
            var cover = WebUtility.HtmlDecode(html.Split("og:image\" content=\"")[1].Split('"')[0]);
            Assert.StartsWith($"{coral.BaseAddress}{shared.Path}/cover", cover);
            Assert.Equal(HttpStatusCode.OK, await shared.Status(cover));

            // A browser that still has the cookie of a session that ended
            using var login = await shared.Visitor.PostAsJsonAsync("api/auth/local",
                new LocalLoginRequest(CoralApi.Desktop with { Type = Coral.Database.Models.DeviceType.Web }), CoralApi.Json);
            shared.Visitor.DefaultRequestHeaders.Add("Cookie", login.Headers.GetValues("Set-Cookie").Select(c => c.Split(';')[0]));
            (await shared.Visitor.PostAsync("api/auth/logout", null)).EnsureSuccessStatusCode();
            Assert.Equal(HttpStatusCode.Unauthorized, await shared.Status("api/auth/me"));
            Assert.Equal(html, await shared.Visitor.GetStringAsync(page));

            (await shared.Admin.Http.DeleteAsync($"api/shared-links/{shared.Link.Id}")).EnsureSuccessStatusCode();
            using var disabled = await shared.Visitor.GetAsync(page);
            var gone = await disabled.Content.ReadAsStringAsync();
            Assert.Contains("<meta property=\"og:title\" content=\"Coral\" />", gone);
            Assert.DoesNotContain("Rings", gone);
            Assert.DoesNotContain(artists[0], gone);
            Assert.DoesNotContain("image", gone);
            Assert.Equal("noindex, nofollow", Assert.Single(disabled.Headers.GetValues("X-Robots-Tag")));
        }
        finally
        {
            Directory.Delete(web, recursive: true);
        }
    }

    [Fact]
    public async Task ADisabledLink_StopsAtOnce_AndUndoBringsItBack()
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral, downloads: true);
        var album = await Get<SharedAlbumDto>(shared.Visitor, shared.Path);
        var key = album.Tracks[0].Key;
        var stream = await Get<SharedStreamDto>(shared.Visitor, $"{shared.Path}/tracks/{key}/stream");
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

    /// <summary>
    /// A stream's address gives only its own files. On Windows a backslash or a drive in the name once led out of its folder.
    /// </summary>
    [Fact]
    public async Task AStreamsAddress_GivesOnlyItsOwnFiles()
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral);
        var key = (await Get<SharedAlbumDto>(shared.Visitor, shared.Path)).Tracks[0].Key;
        var stream = (await Get<SharedStreamDto>(shared.Visitor, $"{shared.Path}/tracks/{key}/stream")).Link;
        var outside = Path.Combine(ApplicationConfiguration.HLSDirectory, "outside.mp4");
        await File.WriteAllTextAsync(outside, "not a stream");
        try
        {
            foreach (var name in new[] { @"..\outside.mp4", "../outside.mp4", outside })
            {
                Assert.NotEqual(HttpStatusCode.OK, await shared.Status(stream.Replace("playlist.m3u8", Uri.EscapeDataString(name))));
                // Both addresses read their files here. A server decodes a backslash, and never a slash
                var answer = await HlsFiles.Open(Guid.NewGuid(), name, new DefaultHttpContext().Response, NullLogger.Instance);
                Assert.IsNotType<FileStreamResult>(answer);
            }
        }
        finally
        {
            File.Delete(outside);
        }
    }

    /// <summary>Also by the old id of an album whose files went there: a page opened before the scan still has it.</summary>
    [Fact]
    public async Task AnUnknownAlbum_CantBeShared()
    {
        await using var coral = await LibraryFixture.Start();
        using var shared = await Share(coral);
        await using var scope = coral.App.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CoralDbContext>();
        var album = db.Albums.Where(a => a.Id == shared.Link.Album.Id);
        var key = await album.Select(a => a.GroupKey).SingleAsync();
        var oldId = Guid.NewGuid();
        db.AlbumRedirects.Add(new AlbumRedirect { FromAlbumId = oldId, ToAlbumId = shared.Link.Album.Id, Name = "Before the scan" });
        await db.SaveChangesAsync();
        try
        {
            await album.ExecuteUpdateAsync(set => set.SetProperty(a => a.GroupKey, "unknown:Jupiter"));
            foreach (var id in new[] { shared.Link.Album.Id, oldId })
            {
                using var answer = await shared.Admin.Http.PostAsJsonAsync("api/shared-links", new CreateSharedLinkRequest(id, true, null), CoralApi.Json);
                Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
            }
        }
        finally
        {
            await album.ExecuteUpdateAsync(set => set.SetProperty(a => a.GroupKey, key));
            await db.AlbumRedirects.Where(r => r.FromAlbumId == oldId).ExecuteDeleteAsync();
        }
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
        Assert.Equal($"01 {album.Tracks[0].Title}.flac", name);
        var stored = Directory.EnumerateFiles(TestFolders.Music, "*.flac", SearchOption.AllDirectories).Select(File.ReadAllBytes).ToList();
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
