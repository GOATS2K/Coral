using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;

namespace Coral.Desktop.Tests;

/// <summary>
/// Renders the artist page on the kiruna coral server, as the web draws it, for the task's screenshots: Hybrid Minds
/// (3 albums and a compilation), and the same artist with 300 releases (the library's albums again under new ids, see
/// <see cref="ManyReleases"/>). The list, scrolled so the small bar shows, a row under the mouse, the pill bar with a
/// type picked there, and the grid, dark and light, in a wide window and a tablet-sized one. Saves PNGs to
/// CORAL_VIEW_OUT; returns at once without the server. CORAL_VIEW_ARTIST names another artist.
/// </summary>
[Collection(nameof(Snapshots))]
public class ArtistDiscographyViewTests
{
    [AvaloniaFact]
    public async Task DrawTheArtistPage()
    {
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (RealServer.Url is null || dir is null) return;
        var real = await RealServer.SignIn();
        var albums = await real.AllAlbums();
        // CORAL_VIEW_ARTIST picks another artist, for a server with other music.
        var named = Environment.GetEnvironmentVariable("CORAL_VIEW_ARTIST");
        var artist = named is null ? albums.First(a => a.Name == "Elements").Artists[0] : albums.SelectMany(a => a.Artists).First(x => x.Name == named);
        var api = ManyReleases.Wrap(real, artist.Id, albums.Where(a => a.Artists.Count > 0 && a.Artists[0].Name != "Various Artists").ToList());
        Motion.Override = true;
        var ui = await ViewShell.Create(api, name: "artist-page");
        var shell = ui.Shell;
        try
        {
            foreach (var (width, height, size) in new[] { (1440, 900, "wide"), (900, 1100, "tablet") })
            {
                var window = ui.Window(width, height);
                try
                {
                    foreach (var (variant, theme) in new[] { (ThemeVariant.Dark, "dark"), (ThemeVariant.Light, "light") })
                    {
                        Application.Current!.RequestedThemeVariant = variant;
                        ManyReleases.On = false;
                        await Open(shell, artist, list: true);
                        await Save(window, dir, $"{size}-list-{theme}.png");
                        ScrollIntoTracks(window);
                        // The mouse on a row in the scrolled list: its highlight reaches past the cover's edge and the times.
                        var row = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr") && b.IsEffectivelyVisible)
                            .First(b => b.TranslatePoint(new Point(0, 0), window) is { Y: > 400 });
                        var at = row.TranslatePoint(new Point(row.Bounds.Width / 2, row.Bounds.Height / 2), window)!.Value;
                        window.MouseMove(at, RawInputModifiers.None);
                        await Save(window, dir, $"{size}-list-hover-{theme}.png");
                        window.MouseMove(new Point(1, 1), RawInputModifiers.None);
                        await Open(shell, artist, list: false);
                        await Save(window, dir, $"{size}-grid-{theme}.png");

                        ManyReleases.On = true;
                        await Open(shell, artist, list: true);
                        await Save(window, dir, $"{size}-many-list-{theme}.png");
                        ScrollIntoTracks(window);
                        await Save(window, dir, $"{size}-list-small-bar-{theme}.png");
                        Scroll(window, 6000);
                        await Save(window, dir, $"{size}-many-list-scrolled-{theme}.png");
                        // The pill bar under the top bar: EPs picked there, the pills stay where they are.
                        await Pick(window, "EPs");
                        await Save(window, dir, $"{size}-many-pill-bar-eps-{theme}.png");
                        await Pick(window, "All");
                        await Open(shell, artist, list: false);
                        Scroll(window, 380);
                        await Save(window, dir, $"{size}-many-grid-{theme}.png");
                    }
                }
                finally
                {
                    window.Close();
                }
            }
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
            Motion.Override = null;
            ManyReleases.On = false;
        }
    }

    private static async Task Open(ShellViewModel shell, SimpleArtistDto artist, bool list)
    {
        shell.OpenArtist(artist.Id, artist.Name);
        await Settle(shell);
        if (shell.CurrentPage!.ListView == list) return;
        shell.CurrentPage!.ListView = list;
        await Settle(shell);
    }

    /// <summary>Scrolls the first release's line just under the top bar, so its tracks scroll and the small bar shows.</summary>
    private static void ScrollIntoTracks(Window window)
    {
        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
        var line = window.GetVisualDescendants().OfType<ReleaseTracksView>().First().FindControl<Border>("Line")!;
        var bottom = line.TranslatePoint(new Point(0, line.Bounds.Height), scroller)!.Value.Y + scroller.Offset.Y;
        scroller.Offset = new Vector(0, bottom - 40);
    }

    /// <summary>A pill in the pill bar under the top bar.</summary>
    private static async Task Pick(Window window, string pill)
    {
        var bar = window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "PillBar");
        bar.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == pill).Command!.Execute(null);
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static void Scroll(Window window, double y)
    {
        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
        scroller.Offset = new Vector(0, y);
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static async Task Save(Window window, string dir, string name)
    {
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(600));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
    }

    /// <summary>
    /// The real server's API, but one artist has 300 releases: the given albums again and again under new ids (30
    /// albums, 90 EPs, 170 singles, 10 featured in). Album() maps a new id back to its album.
    /// </summary>
    public class ManyReleases : DispatchProxy
    {
        public static bool On;
        private ICoralApi _inner = null!;
        private Guid _artist;
        private readonly Dictionary<Guid, Guid> _real = [];
        private ArtistDto? _many;
        private IReadOnlyList<SimpleAlbumDto> _albums = [];

        public static ICoralApi Wrap(ICoralApi inner, Guid artist, IReadOnlyList<SimpleAlbumDto> albums)
        {
            var api = Create<ICoralApi, ManyReleases>();
            var me = (ManyReleases)(object)api;
            (me._inner, me._artist, me._albums) = (inner, artist, albums);
            return api;
        }

        protected override object? Invoke(MethodInfo? method, object?[]? args)
        {
            if (On && method!.Name == nameof(ICoralApi.Artist) && (Guid)args![0]! == _artist) return Many();
            if (method!.Name == nameof(ICoralApi.Album) && _real.TryGetValue((Guid)args![0]!, out var real)) return Album((Guid)args[0]!, real);
            try { return method.Invoke(_inner, args); }
            catch (TargetInvocationException e) { throw e.InnerException!; }
        }

        private async Task<AlbumDto> Album(Guid id, Guid real) => await _inner.Album(real) with { Id = id };

        private async Task<ArtistDto> Many()
        {
            if (_many is not null) return _many;
            var artist = await _inner.Artist(_artist);
            var me = new SimpleArtistDto { Id = artist.Id, Name = artist.Name, Favorited = false };
            SimpleAlbumDto Copy(int i)
            {
                var a = _albums[i % _albums.Count];
                var id = Guid.Parse($"{a.Id.ToString()[..24]}{i:D12}");
                _real[id] = a.Id;
                return a with { Id = id };
            }
            var releases = Enumerable.Range(0, 290).Select(i => Copy(i) with
            {
                Artists = [me], Type = i < 30 ? AlbumType.Album : i < 120 ? AlbumType.EP : AlbumType.Single, ReleaseYear = 2024 - i / 14,
            }).ToList();
            return _many = artist with { Releases = releases, FeaturedIn = Enumerable.Range(290, 10).Select(Copy).ToList() };
        }
    }

    private static async Task Pump(Func<bool> until, TimeSpan max)
    {
        var end = DateTime.UtcNow + max;
        while (DateTime.UtcNow < end)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            if (until()) return;
            await Task.Delay(20);
        }
    }
}
