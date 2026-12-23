using System.Reflection;
using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Styling;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Theme;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// DESIGN REVIEW: the artist page's discography with a release's tracklist open, options A (below) and B (side), on
/// the kiruna coral server. An artist with 4 releases (Hybrid Minds), and one with 300: CORAL_BIG_ARTIST names a JSON
/// artist built from the server's real albums, and CORAL_BIG_MAP maps its release ids to real albums. Saves PNGs to
/// CORAL_VIEW_OUT; returns at once without the server.
/// </summary>
[Collection(nameof(Snapshots))]
public class ArtistDiscographyViewTests
{
    private static readonly Guid Small = Guid.Parse("12176244-db64-4a14-bfef-ca02768c682f");

    [AvaloniaFact]
    public async Task DrawTheOptions()
    {
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        var bigPath = Environment.GetEnvironmentVariable("CORAL_BIG_ARTIST");
        var mapPath = Environment.GetEnvironmentVariable("CORAL_BIG_MAP");
        if (RealServer.Url is null || dir is null || bigPath is null || mapPath is null) return;
        var big = JsonSerializer.Deserialize<ArtistDto>(File.ReadAllText(bigPath), CoralApi.Json)!;
        var map = JsonSerializer.Deserialize<Dictionary<Guid, Guid>>(File.ReadAllText(mapPath))!;
        var api = BigArtistApi.Wrap(await RealServer.SignIn(), big, map);
        Motion.Override = true;
        var ui = await ViewShell.Create(api, name: "artist-disco");
        var shell = ui.Shell;
        var window = ui.Window(1440, 1300);
        try
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Light;
            foreach (var design in new[] { "below", "side" })
            {
                ArtistPageViewModel.Design = design;
                shell.OpenArtist(Small, "Hybrid Minds");
                await Settle(shell);
                OpenCard(shell, 0, 0);
                await Settle(shell);
                await Save(window, dir, $"{(design == "below" ? "A" : "B")}-small-open-light.png");
            }
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            foreach (var design in new[] { "below", "side" })
            {
                ArtistPageViewModel.Design = design;
                var o = design == "below" ? "A" : "B";
                shell.OpenArtist(Small, "Hybrid Minds");
                await Settle(shell);
                await Save(window, dir, $"{o}-small.png");
                OpenCard(shell, 0, 0);
                await Settle(shell);
                await Save(window, dir, $"{o}-small-open.png");

                shell.OpenArtist(big.Id, big.Name);
                await Settle(shell);
                OpenCard(shell, 1, 4);
                await Settle(shell);
                if (design == "below") Scroll(window, 560);
                await Save(window, dir, $"{o}-big-open.png");
            }
        }
        finally
        {
            ArtistPageViewModel.Design = "below";
            Application.Current!.RequestedThemeVariant = ThemeVariant.Default;
            window.Close();
            Motion.Override = null;
        }
    }

    private static void OpenCard(ShellViewModel shell, int section, int card)
    {
        var page = Assert.IsType<ArtistPageViewModel>(shell.CurrentPage);
        page.Releases[section].Rows.OfType<CardGridRow>().SelectMany(r => r.Cards).ElementAt(card).OpenCommand.Execute(null);
    }

    private static void Scroll(Window window, double y)
    {
        var scroller = window.GetVisualDescendants().OfType<ScrollViewer>().First(s => s.Name == "Scroller");
        scroller.Offset = new Avalonia.Vector(0, y);
    }

    private static async Task Settle(ShellViewModel shell)
    {
        await Pump(() => shell.CurrentPage is { IsLoading: false, Extras.IsCompleted: true }, TimeSpan.FromSeconds(20));
        await Pump(() => false, TimeSpan.FromSeconds(2));
    }

    private static async Task Save(Window window, string dir, string name)
    {
        Directory.CreateDirectory(dir);
        await Pump(() => false, TimeSpan.FromMilliseconds(400));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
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

/// <summary>The real API, except one artist with a made-up discography of real albums.</summary>
public class BigArtistApi : DispatchProxy
{
    private ICoralApi _real = null!;
    private ArtistDto _big = null!;
    private Dictionary<Guid, Guid> _map = null!;

    internal static ICoralApi Wrap(ICoralApi real, ArtistDto big, Dictionary<Guid, Guid> map)
    {
        var proxy = Create<ICoralApi, BigArtistApi>();
        var me = (BigArtistApi)(object)proxy;
        me._real = real;
        me._big = big;
        me._map = map;
        return proxy;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        if (method!.Name == nameof(ICoralApi.Artist) && args![0] is Guid id && id == _big.Id) return Task.FromResult(_big);
        if (method.Name == nameof(ICoralApi.Album) && args![0] is Guid album && _map.TryGetValue(album, out var real))
            return _real.Album(real).ContinueWith(t => t.Result with { Id = album }, TaskScheduler.Default);
        return method.Invoke(_real, args);
    }
}
