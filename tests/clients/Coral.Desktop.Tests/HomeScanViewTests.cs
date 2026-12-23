using System.Net;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using SkiaSharp;

namespace Coral.Desktop.Tests;

/// <summary>The scan card on Home, drawn by the real view.</summary>
[Collection(nameof(Snapshots))]
public class HomeScanViewTests
{
    private static readonly string[] Names = ["Harbour Lights", "Paper Moons", "Night Bus", "Low Tide", "Glass Garden", "Second Sun", "Slow Rivers", "Northern Line", "Amber", "Static Bloom", "Undertow", "Small Hours"];
    private static readonly string[] Artists = ["Maren Vale", "Tidewater", "Kestrel", "Ola Finch", "The Quiet Post", "Juno Park"];

    [AvaloniaFact]
    public async Task Draw()
    {
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        ImageStore.Shared.UseThisComputer(new Covers());
        var api = Make.Api(admin: true);
        api.Base.Returns(ThisComputer.Base);
        api.Resolve(Arg.Any<string?>()).Returns(c => c.Arg<string?>() is { } p ? new Uri(ThisComputer.Base, p) : null);
        var albums = Names.Select((n, i) => new SimpleAlbumDto
        {
            Id = Guid.NewGuid(), Name = n, ReleaseYear = 2009 + i, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
            Artists = [new SimpleArtistDto { Id = Guid.NewGuid(), Name = Artists[i % Artists.Length], Favorited = false }],
            Artworks = new ArtworkDto { Small = $"/c/{i}", Medium = $"/c/{i}", Original = $"/c/{i}", Colors = [] },
        }).ToList();
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>(albums.Take(6).ToList()));
        api.MostPlayedAlbums(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        api.AlbumRecommendations(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>(albums));
        api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RecentlyPlayedDto>>([]));
        var ui = await ViewShell.Create(api, name: "home-scan");
        var window = ui.Window(1280, 860);
        try
        {
            ui.Shell.GoHomeCommand.Execute(null);
            var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
            await ServerModeViewTests.Pump(() => !home.IsLoading && home.Sections.Count > 0, TimeSpan.FromSeconds(10));
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                Application.Current!.RequestedThemeVariant = theme;
                home.ScanLine = "Scanning";
                home.ScanFraction = 0;
                await Save(window, dir, $"{theme}-start.png");
                home.ScanLine = $"Scanning · {3240:N0} of {8300:N0} tracks";
                home.ScanFraction = 3240 / 8300.0;
                await Save(window, dir, $"{theme}-scan.png");
            }
            home.ScanLine = null;
            await Save(window, dir, "after.png");
        }
        finally
        {
            Application.Current!.RequestedThemeVariant = ThemeVariant.Dark;
            window.Close();
        }
    }

    private static async Task Save(Window window, string dir, string name)
    {
        await ServerModeViewTests.Pump(() => false, TimeSpan.FromSeconds(1));
        window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name));
    }

    /// <summary>Plain two-colour covers.</summary>
    private sealed class Covers : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            _ = int.TryParse(request.RequestUri!.Segments[^1], out var i);
            using var surface = SKSurface.Create(new SKImageInfo(600, 600));
            surface.Canvas.Clear(SKColor.FromHsl(i * 47 % 360, 42, 34));
            using var paint = new SKPaint { Color = SKColor.FromHsl((i * 47 + 40) % 360, 60, 66), IsAntialias = true };
            if (i % 3 == 0) surface.Canvas.DrawCircle(300, 330, 170, paint);
            else if (i % 3 == 1) surface.Canvas.DrawRect(90, 300, 420, 60 + i * 12, paint);
            else for (var k = 0; k < 5; k++) surface.Canvas.DrawRect(80 + k * 95, 480 - k * 70, 50, 60 + k * 70, paint);
            using var data = surface.Snapshot().Encode(SKEncodedImageFormat.Png, 90);
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(data.ToArray()) });
        }
    }
}
