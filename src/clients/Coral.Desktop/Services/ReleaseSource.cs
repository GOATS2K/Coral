using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace Coral.Desktop.Services;

/// <summary>One release's feed: <c>releases.&lt;channel&gt;.json</c>, its signature, and where its files are.</summary>
/// <param name="Locate">A file name in the feed → its URL or path; null when the release has no such file.</param>
/// <param name="Notes">The release's notes (GitHub's release text), for packages whose feed has none.</param>
public sealed record SignedFeed(string Origin, byte[] Json, byte[]? Signature, Func<string, string?> Locate, string? Notes = null);

/// <summary>Where the feeds come from: GitHub's releases, or a folder (CI's update test).</summary>
public interface IFeedReader
{
    Task<IReadOnlyList<SignedFeed>> Feeds(string channel, CancellationToken cancellationToken);
}

/// <summary>
/// Velopack's update source, with Coral's checks: a feed counts only when its <c>.sig</c> verifies with
/// one of the <see cref="UpdateKey"/>s; a feed that doesn't makes the whole check fail (<see cref="FeedSignatureException"/>).
/// Each package's SHA-256 and size come from the signed feed; Velopack checks them after the download.
/// </summary>
public sealed class CoralReleaseSource(IFeedReader reader, IReadOnlyList<string> keys, HttpClient http, string? expectedChannel = null) : IUpdateSource
{
    public const string PackageId = "CoralDesktop";

    /// <summary>This app's channel: <c>desktop-&lt;rid&gt;</c> (package.sh packs each RID in its own).</summary>
    public static string ChannelForThisApp => $"desktop-{System.Runtime.InteropServices.RuntimeInformation.RuntimeIdentifier}";

    private readonly string _channel = expectedChannel ?? ChannelForThisApp;

    /// <summary>A file name → where it is, from the feeds read last. Swapped in one step.</summary>
    private volatile IReadOnlyDictionary<string, string> _files = new Dictionary<string, string>();

    public async Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null,
        VelopackAsset? latestLocalRelease = null)
    {
        // A feed counts only for Coral Desktop on this platform: a correctly signed feed of another RID is refused.
        if (!string.Equals(channel, _channel, StringComparison.Ordinal))
            throw new FeedMismatchException($"Velopack asked for channel {channel}; this app is {_channel}.");
        var feeds = await reader.Feeds(_channel, CancellationToken.None);
        var assets = new List<VelopackAsset>();
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        Exception? refused = null;
        var accepted = 0;
        foreach (var feed in feeds)
        {
            // A feed no key verifies, or one for another app, is skipped: after a key is replaced, older releases'
            // feeds are signed with a key this app no longer trusts. The check fails only when no feed counts.
            if (Accept(feed) is { } why)
            {
                refused ??= why;
                Console.Error.WriteLine($"[Coral] updates: skipped a feed: {why.Message}");
                continue;
            }
            accepted++;
            foreach (var asset in Full(feed))
            {
                if (feed.Locate(asset.FileName) is not { } where) continue;
                files[asset.FileName] = where;
                // Shown as what is new: text only, never trusted for anything else.
                if (string.IsNullOrWhiteSpace(asset.NotesMarkdown) && feed.Notes is { Length: > 0 } notes) asset.NotesMarkdown = notes;
                assets.Add(asset);
            }
        }
        if (accepted == 0 && refused is not null) throw refused;
        _files = files;
        return new VelopackAssetFeed { Assets = assets.ToArray() };
    }

    /// <summary>Null when the feed counts; else why not (<see cref="FeedSignatureException"/>, <see cref="FeedMismatchException"/>).</summary>
    private Exception? Accept(SignedFeed feed)
    {
        if (feed.Signature is null || !UpdateKey.Verify(keys, feed.Json, feed.Signature))
            return new FeedSignatureException($"The update feed of {feed.Origin} has no valid signature.");
        try
        {
            foreach (var asset in Full(feed))
                if (asset.PackageId != PackageId || asset.FileName != $"{PackageId}-{asset.Version}-{_channel}-full.nupkg")
                    return new FeedMismatchException(
                        $"The update feed of {feed.Origin} has {asset.PackageId} {asset.FileName}, which is not Coral Desktop for {_channel}.");
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or FormatException or ArgumentException)
        {
            return new FeedMismatchException($"The update feed of {feed.Origin} can't be read: {e.Message}");
        }
        return null;
    }

    /// <summary>Full packages only: a package rebuilt from deltas is not hashed again (Velopack's UpdateManager).</summary>
    private static IEnumerable<VelopackAsset> Full(SignedFeed feed) =>
        VelopackAssetFeed.FromJson(Encoding.UTF8.GetString(feed.Json).TrimStart('\uFEFF')).Assets.Where(a => a.Type == VelopackAssetType.Full);

    public async Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress,
        CancellationToken cancelToken = default)
    {
        if (!_files.TryGetValue(releaseEntry.FileName, out var where))
            throw new InvalidOperationException($"{releaseEntry.FileName} is not in the update feed.");
        await Copy(where, localFile, releaseEntry.Size, progress, cancelToken);
    }

    private async Task Copy(string where, string localFile, long size, Action<int> progress, CancellationToken cancellationToken)
    {
        Stream source;
        HttpResponseMessage? response = null;
        if (Uri.TryCreate(where, UriKind.Absolute, out var uri) && uri.Scheme is "https" or "http")
        {
            response = await http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();
            source = await response.Content.ReadAsStreamAsync(cancellationToken);
        }
        else source = File.OpenRead(where);
        try
        {
            await using var target = new FileStream(localFile, FileMode.Create, FileAccess.Write, FileShare.None, 81920, useAsync: true);
            var buffer = new byte[81920];
            long done = 0;
            var shown = -1;
            int n;
            while ((n = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, n), cancellationToken);
                done += n;
                var percent = size > 0 ? (int)Math.Min(100, done * 100 / size) : 0;
                if (percent != shown) progress(shown = percent);
            }
            // A connection that ends early: Velopack's size check would catch it, this says what happened.
            if (size > 0 && done != size) throw new IOException($"The download ended after {done} of {size} bytes.");
        }
        finally
        {
            await source.DisposeAsync();
            response?.Dispose();
        }
    }
}

/// <summary>A feed whose signature doesn't verify with the app's key.</summary>
public sealed class FeedSignatureException(string message) : Exception(message);

/// <summary>A signed feed for another app or platform (its package id or channel isn't this app's).</summary>
public sealed class FeedMismatchException(string message) : Exception(message);

/// <summary>
/// GitHub's public releases of GOATS2K/Coral (no token). Drafts never show without a token; pre-releases only when
/// <paramref name="prerelease"/>. Each release that has Desktop's feed for the channel gives it with its <c>.sig</c>;
/// the server zips in the same release are never read.
/// </summary>
public sealed class GitHubFeedReader(HttpClient http, bool prerelease) : IFeedReader
{
    public static readonly Uri Releases = new("https://api.github.com/repos/GOATS2K/Coral/releases?per_page=30");

    private sealed record Asset(string Name, string Url);

    public async Task<IReadOnlyList<SignedFeed>> Feeds(string channel, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, Releases);
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var response = await http.SendAsync(request, cancellationToken);
        response.EnsureSuccessStatusCode();
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var json = await JsonDocument.ParseAsync(body, cancellationToken: cancellationToken);
        var feedName = FeedName(channel);
        var feeds = new List<SignedFeed>();
        foreach (var release in json.RootElement.EnumerateArray())
        {
            if (release.TryGetProperty("draft", out var draft) && draft.GetBoolean()) continue;
            if (!prerelease && release.TryGetProperty("prerelease", out var pre) && pre.GetBoolean()) continue;
            var assets = release.GetProperty("assets").EnumerateArray()
                .Select(a => new Asset(a.GetProperty("name").GetString() ?? "", a.GetProperty("browser_download_url").GetString() ?? ""))
                .Where(a => a.Url.StartsWith("https://", StringComparison.Ordinal))
                .ToDictionary(a => a.Name, a => a.Url, StringComparer.OrdinalIgnoreCase);
            if (!assets.TryGetValue(feedName, out var feedUrl)) continue;
            var tag = release.TryGetProperty("tag_name", out var t) ? t.GetString() : "a release";
            var feedJson = await http.GetByteArrayAsync(feedUrl, cancellationToken);
            var signature = assets.TryGetValue(feedName + ".sig", out var sigUrl) ? await http.GetByteArrayAsync(sigUrl, cancellationToken) : null;
            var notes = release.TryGetProperty("body", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : null;
            feeds.Add(new SignedFeed(tag ?? "a release", feedJson, signature, name => assets.GetValueOrDefault(name), notes));
        }
        return feeds;
    }

    public static string FeedName(string channel) => $"releases.{channel}.json";
}

/// <summary>A folder with one feed, its .sig and its packages (CI's update test: --update-from).</summary>
public sealed class FolderFeedReader(string folder) : IFeedReader
{
    public async Task<IReadOnlyList<SignedFeed>> Feeds(string channel, CancellationToken cancellationToken)
    {
        var path = Path.Combine(folder, GitHubFeedReader.FeedName(channel));
        if (!File.Exists(path)) return [];
        var signature = File.Exists(path + ".sig") ? await File.ReadAllBytesAsync(path + ".sig", cancellationToken) : null;
        return [new SignedFeed(folder, await File.ReadAllBytesAsync(path, cancellationToken), signature,
            name => File.Exists(Path.Combine(folder, name)) ? Path.Combine(folder, name) : null)];
    }
}

/// <summary>
/// The same as <see cref="FolderFeedReader"/>, served over HTTP (CI's update test: a server that cuts the download off).
/// Package URLs are relative to <paramref name="folder"/>.
/// </summary>
public sealed class WebFolderFeedReader(HttpClient http, Uri folder) : IFeedReader
{
    public async Task<IReadOnlyList<SignedFeed>> Feeds(string channel, CancellationToken cancellationToken)
    {
        var name = GitHubFeedReader.FeedName(channel);
        using var feed = await http.GetAsync(new Uri(folder, name), cancellationToken);
        if (!feed.IsSuccessStatusCode) return [];
        using var sig = await http.GetAsync(new Uri(folder, name + ".sig"), cancellationToken);
        return [new SignedFeed(folder.ToString(), await feed.Content.ReadAsByteArrayAsync(cancellationToken),
            sig.IsSuccessStatusCode ? await sig.Content.ReadAsByteArrayAsync(cancellationToken) : null,
            file => new Uri(folder, Uri.EscapeDataString(file)).ToString())];
    }
}
