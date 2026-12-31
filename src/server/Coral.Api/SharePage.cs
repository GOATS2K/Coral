using System.Text.Encodings.Web;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Services.Sharing;

namespace Coral.Api;

/// <summary>
/// The web client's page for a shared album. Chat apps run no JavaScript, so what their preview card shows is in the HTML:
/// the album, its artists and its cover, and the page's title. A link that doesn't work gives a card with Coral alone.
/// </summary>
public static class SharePage
{
    private const string Site = "Coral";
    private const string TitleInHtml = "<title>Coral</title>";

    public static async Task<IResult> Get(string token, HttpRequest request, IWebHostEnvironment environment,
        SharedLinkService links, SharedAlbumService albums)
    {
        var file = environment.WebRootFileProvider.GetFileInfo("index.html");
        if (!file.Exists)
            return Results.NotFound();
        string html;
        using (var reader = new StreamReader(file.CreateReadStream()))
            html = await reader.ReadToEndAsync();

        var album = await links.Find(token) is { } link ? await albums.Album(link) : null;
        var title = album == null ? Site : $"{album.Name} by {ArtistLine(album)} · {Site}";
        var cover = album?.Artworks?.Medium is { Length: > 0 } path ? Origin(request) + path : null;
        string[] tags =
        [
            $"<title>{HtmlEncoder.Default.Encode(title)}</title>",
            Tag("property", "og:site_name", Site),
            Tag("property", "og:type", album == null ? "website" : "music.album"),
            Tag("property", "og:title", title),
            Tag("name", "twitter:card", "summary"),
            Tag("name", "twitter:title", title),
            .. cover == null ? [] : new[] { Tag("property", "og:image", cover), Tag("name", "twitter:image", cover) },
        ];
        request.HttpContext.Response.Headers.CacheControl = "no-cache";
        return Results.Content(html.Replace(TitleInHtml, string.Join("\n    ", tags)), "text/html; charset=utf-8");
    }

    private static string Tag(string kind, string name, string content) =>
        $"<meta {kind}=\"{name}\" content=\"{HtmlEncoder.Default.Encode(content)}\" />";

    /// <summary>As the album page shows them (format.ts in Coral.Web): "A", "A &amp; B", "A, B &amp; C" or Various Artists.</summary>
    private static string ArtistLine(SharedAlbumDto album) =>
        album.Type == AlbumType.Compilation || album.Artists.Count > 3 ? "Various Artists"
        : album.Artists.Count < 2 ? string.Concat(album.Artists)
        : $"{string.Join(", ", album.Artists.SkipLast(1))} & {album.Artists[^1]}";

    /// <summary>Cards need whole addresses. Behind a reverse proxy the visitor's scheme is in a header.</summary>
    private static string Origin(HttpRequest request) =>
        $"{(request.Headers["X-Forwarded-Proto"].FirstOrDefault() is { Length: > 0 } scheme ? scheme : request.Scheme)}://{request.Host}";
}
