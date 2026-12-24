using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>
/// Four-digit track numbers keep the 24 px number column, so titles stay where they are on every album. The number
/// is a little smaller and grows into the row's space on its left.
/// </summary>
[Collection(nameof(Snapshots))]
public class TrackNumberViewTests
{
    private record Row(double TitleLeft, double NumberLeft, double NumberRight, double ColumnRight, double RowLeft);

    [AvaloniaFact]
    public async Task AFourDigitNumberGrowsToTheLeft_AndTheTitlesStay()
    {
        var api = Make.Api();
        var shell = (await ViewShell.Create(api, name: "track-numbers")).Shell;
        var plain = await Rows(shell, api, Album(1, 12));
        var wide = await Rows(shell, api, Album(1001, 12));

        Assert.Equal(plain.Select(r => r.TitleLeft), wide.Select(r => r.TitleLeft));
        Assert.All(wide, r =>
        {
            Assert.Equal(r.ColumnRight, r.NumberRight, 0.5);
            Assert.True(r.NumberLeft >= r.RowLeft + 4, $"{r.NumberLeft} is less than 4 px from the row's edge ({r.RowLeft})");
        });
        // One and two digits stay centred in the column
        Assert.All(plain, r => Assert.Equal(r.ColumnRight - 12, (r.NumberLeft + r.NumberRight) / 2, 0.5));
    }

    /// <summary>
    /// Before and after pictures: a real album's track list as it is, and with its numbers from 1001, dark and light.
    /// Needs KIRUNA_SERVICE_CORAL_URL and CORAL_VIEW_OUT; returns at once without them.
    /// </summary>
    [AvaloniaFact]
    public async Task RealAlbumWithFourDigitNumbers()
    {
        var dir = Environment.GetEnvironmentVariable("CORAL_VIEW_OUT");
        if (RealServer.Url is null || dir is not { Length: > 0 }) return;
        var real = await RealServer.SignIn();
        AlbumDto? album = null;
        foreach (var a in await real.AllAlbums())
            if ((album = await real.Album(a.Id)).Tracks.Count == 12) break;
        Assert.NotNull(album);
        var api = Make.Api();
        var shell = (await ViewShell.Create(api, name: "track-numbers-real")).Shell;
        var app = Application.Current!;
        try
        {
            foreach (var theme in new[] { ThemeVariant.Dark, ThemeVariant.Light })
            {
                app.RequestedThemeVariant = theme;
                foreach (var from in new[] { 1, 1001 })
                {
                    var numbered = album with
                    {
                        Id = Guid.NewGuid(),
                        Tracks = album.Tracks.Select(t => t with { TrackNumber = t.TrackNumber + from - 1 }).ToList(),
                    };
                    var window = await Open(shell, api, numbered);
                    var rows = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr")).ToList();
                    var top = rows[0].TranslatePoint(default, window)!.Value;
                    var bottom = rows[^1].TranslatePoint(new Point(0, rows[^1].Bounds.Height), window)!.Value;
                    using var frame = window.CaptureRenderedFrame()!;
                    var t = theme == ThemeVariant.Dark ? "dark" : "light";
                    Crop(frame, new PixelRect((int)top.X - 8, (int)top.Y - 4, 420, (int)(bottom.Y - top.Y) + 8))
                        .Save(Path.Combine(dir, $"desktop-{t}-{from}.png"));
                    window.Close();
                }
            }
        }
        finally
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
        }
    }

    private static AlbumDto Album(int from, int count)
    {
        var id = Guid.NewGuid();
        return new AlbumDto
        {
            Id = id, Name = "Album", Artists = [], ReleaseYear = 2021, CreatedAt = DateTimeOffset.Now, Favorited = false, Genres = [],
            Tracks = Enumerable.Range(0, count).Select(i => Make.Track($"Track {i + 1}", id) with { TrackNumber = from + i }).ToList(),
        };
    }

    private static async Task<Window> Open(ShellViewModel shell, ICoralApi api, AlbumDto album)
    {
        api.Album(album.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(album));
        var page = new AlbumPageViewModel(shell, album.Id);
        var window = new Window { Width = 1200, Height = 1400, Content = new AlbumView { DataContext = page } };
        window.Show();
        await page.EnsureLoaded();
        Dispatcher.UIThread.RunJobs();
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        window.UpdateLayout();
        return window;
    }

    private static async Task<List<Row>> Rows(ShellViewModel shell, ICoralApi api, AlbumDto album)
    {
        var window = await Open(shell, api, album);
        var rows = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tr")).Select(row =>
        {
            var grid = row.GetVisualDescendants().OfType<Avalonia.Controls.Grid>().First();
            var number = row.GetVisualDescendants().OfType<Viewbox>().Single();
            var title = row.GetVisualDescendants().OfType<TextBlock>().First(b => b.Classes.Contains("title"));
            double X(Visual v, double x = 0) => v.TranslatePoint(new Point(x, 0), window)!.Value.X;
            return new Row(X(title), X(number), X(number, number.Bounds.Width), X(grid, 32), X(row));
        }).ToList();
        window.Close();
        Assert.Equal(album.Tracks.Count, rows.Count);
        return rows;
    }

    private static Avalonia.Media.Imaging.WriteableBitmap Crop(Avalonia.Media.Imaging.WriteableBitmap frame, PixelRect area)
    {
        using var src = frame.Lock();
        var a = area.Intersect(new PixelRect(src.Size));
        var cut = new Avalonia.Media.Imaging.WriteableBitmap(a.Size, new Vector(96, 96), src.Format, Avalonia.Platform.AlphaFormat.Premul);
        using var dst = cut.Lock();
        var row = new byte[a.Width * 4];
        for (var r = 0; r < a.Height; r++)
        {
            System.Runtime.InteropServices.Marshal.Copy(src.Address + (a.Y + r) * src.RowBytes + a.X * 4, row, 0, row.Length);
            System.Runtime.InteropServices.Marshal.Copy(row, 0, dst.Address + r * dst.RowBytes, row.Length);
        }
        return cut;
    }
}
