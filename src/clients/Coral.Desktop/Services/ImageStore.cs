using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Coral.Desktop.Theme;

namespace Coral.Desktop.Services;

/// <summary>
/// Downloads and caches cover art (the artwork endpoints need no token), decoded at the size it is drawn at.
/// Also works out each cover's colours for the accent and the Wash.
/// </summary>
public sealed class ImageStore
{
    public static ImageStore Shared { get; } = new();

    private readonly HttpClient _http;

    public ImageStore() : this(new HttpClientHandler()) { }

    /// <summary>Tests: answers from <paramref name="handler"/>.</summary>
    internal ImageStore(HttpMessageHandler handler) => _http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(30) };

    private HttpClient? _thisComputer;

    /// <summary>Covers of the library on this computer (<see cref="ThisComputer.Base"/>) go through its handler.</summary>
    public void UseThisComputer(HttpMessageHandler handler) =>
        _thisComputer = new HttpClient(handler, disposeHandler: false) { Timeout = TimeSpan.FromSeconds(30) };

    private HttpClient ClientFor(Uri url) => _thisComputer is { } local && ThisComputer.IsBase(url) ? local : _http;

    private readonly Dictionary<string, Task<Bitmap?>> _bitmaps = [];
    private readonly Dictionary<Uri, Task<CoverColors>> _colors = [];
    private readonly LinkedList<string> _order = [];
    private const int MaxBitmaps = 400;

    /// <summary>The image at <paramref name="url"/>, decoded to <paramref name="width"/> pixels wide (0: as is).</summary>
    public Task<Bitmap?> Get(Uri url, int width)
    {
        var key = $"{url}|{width}";
        if (_bitmaps.TryGetValue(key, out var t)) return t;
        t = Load(url, width);
        _bitmaps[key] = t;
        _order.AddLast(key);
        while (_order.Count > MaxBitmaps)
        {
            _bitmaps.Remove(_order.First!.Value);
            _order.RemoveFirst();
        }
        return t;
    }

    private async Task<Bitmap?> Load(Uri url, int width)
    {
        try
        {
            var bytes = await Bytes(url);
            return await Task.Run(() =>
            {
                using var ms = new MemoryStream(bytes);
                return width > 0 ? Bitmap.DecodeToWidth(ms, width, BitmapInterpolationMode.HighQuality) : new Bitmap(ms);
            });
        }
        catch (Exception e)
        {
            // Any failure is "no cover". A cover the server doesn't have needs no stack.
            Console.Error.WriteLine($"[Coral] image {url.AbsolutePath}: {(e is HttpRequestException ? e.Message : e)}");
            return null;
        }
    }

    private readonly Dictionary<Uri, Task<byte[]>> _bytes = [];

    /// <summary>The encoded image at <paramref name="url"/> (cached briefly), e.g. for the OS media controls.</summary>
    public Task<byte[]> Bytes(Uri url)
    {
        // An album without artwork answers 404: asked once a session, not on every track change.
        if (_missing.Contains(url))
            return Task.FromException<byte[]>(new HttpRequestException("Not found (remembered)", null, System.Net.HttpStatusCode.NotFound));
        if (_bytes.TryGetValue(url, out var t) && !t.IsFaulted) return t;
        t = Fetch(url);
        _bytes[url] = t;
        // Keep only a few raw files around; decoded bitmaps are what's reused.
        if (_bytes.Count > 64) _bytes.Remove(_bytes.Keys.First());
        return t;
    }

    private readonly HashSet<Uri> _missing = [];

    private async Task<byte[]> Fetch(Uri url)
    {
        try
        {
            return await ClientFor(url).GetByteArrayAsync(url);
        }
        catch (HttpRequestException e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            _missing.Add(url);
            throw;
        }
    }

    /// <summary>
    /// The colours of a medium cover, or coral when it can't be read. It takes every third pixel, as web does: a browser
    /// shrinks a picture another way, and that can give another colour.
    /// </summary>
    public Task<CoverColors> Colors(Uri? url)
    {
        if (url is null) return Task.FromResult(CoverColors.None);
        if (_colors.TryGetValue(url, out var t)) return t;
        t = ComputeColors(url);
        _colors[url] = t;
        return t;
    }

    private async Task<CoverColors> ComputeColors(Uri url)
    {
        var bmp = await Get(url, 0);
        if (bmp is null) return CoverColors.None;
        return await Task.Run(() =>
        {
            var width = bmp.PixelSize.Width;
            return CoverColors.FromPixels(Pixels(bmp).Where((_, i) => i % width % 3 == 0 && i / width % 3 == 0).ToList());
        });
    }

    private readonly Dictionary<string, Task<PlayColours?>> _dominant = [];

    /// <summary>
    /// The card play circle's colours for a cover (48px), or a playlist mosaic (its covers at 24px each, as the 2×2 image);
    /// computed once per cover and cached. Null when nothing could be read.
    /// </summary>
    public Task<PlayColours?> Dominant(IReadOnlyList<Uri> urls)
    {
        if (urls.Count == 0) return Task.FromResult<PlayColours?>(null);
        var key = string.Join("|", urls);
        if (_dominant.TryGetValue(key, out var t)) return t;
        t = ComputeDominant(urls);
        _dominant[key] = t;
        return t;
    }

    private async Task<PlayColours?> ComputeDominant(IReadOnlyList<Uri> urls)
    {
        var width = urls.Count > 1 ? 24 : 48;
        var bitmaps = await Task.WhenAll(urls.Take(4).Select(u => Get(u, width)));
        var read = bitmaps.OfType<Bitmap>().ToList();
        if (read.Count == 0) return null;
        return await Task.Run(() => DominantColour.From(read.SelectMany(Pixels).ToList()));
    }

    /// <summary>Reads the decoded cover's pixels; Skia decodes to BGRA or RGBA, premultiplied or not (opaque covers either way).</summary>
    private static List<Rgb> Pixels(Bitmap bmp)
    {
        var size = bmp.PixelSize;
        var stride = size.Width * 4;
        var buf = new byte[stride * size.Height];
        var handle = GCHandle.Alloc(buf, GCHandleType.Pinned);
        try
        {
            bmp.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), buf.Length, stride);
        }
        finally
        {
            handle.Free();
        }
        var rgba = bmp.Format == PixelFormat.Rgba8888;
        var pixels = new List<Rgb>(size.Width * size.Height);
        for (var i = 0; i + 3 < buf.Length; i += 4)
        {
            double c0 = buf[i] / 255d, c1 = buf[i + 1] / 255d, c2 = buf[i + 2] / 255d;
            pixels.Add(rgba ? new Rgb(c0, c1, c2) : new Rgb(c2, c1, c0));
        }
        return pixels;
    }
}
