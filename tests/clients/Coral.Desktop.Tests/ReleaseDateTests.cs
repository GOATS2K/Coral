using System.Globalization;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using Coral.Desktop.Views.Controls;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The album page's release date: only the parts the file has, in the system's language and order.</summary>
[Collection(nameof(Snapshots))]
public class ReleaseDateTests
{
    private static string? Text(string date, string culture, bool fullMonth = false) =>
        ReleaseDate.Parse(date)?.Text(CultureInfo.GetCultureInfo(culture), fullMonth);

    private static AlbumDto Album(string? date, int year, Guid id = default, string? genre = null) => new()
    {
        Id = id, Name = "Album", Artists = [], ReleaseYear = year, ReleaseDate = date, CreatedAt = DateTimeOffset.Now, Favorited = false,
        Tracks = [Make.Track("A", id, genre: genre), Make.Track("B", id, genre: genre)], Genres = [],
    };

    [Theory]
    [InlineData("2021-05-14", "en-GB", "14 May 2021")]
    [InlineData("2021-05", "en-GB", "May 2021")]
    [InlineData("2021", "en-GB", "2021")]
    [InlineData("2021-01-01", "en-GB", "1 Jan 2021")]
    [InlineData("2020-12-31", "en-GB", "31 Dec 2020")]
    [InlineData("2021-05-14", "en-US", "May 14, 2021")]
    [InlineData("2021-05-14", "", "14 May 2021")]
    [InlineData("2021-05", "", "May 2021")]
    [InlineData("2021-09-14", "de-DE", "14. Sept. 2021")]
    [InlineData("2021-09-14", "da-DK", "14. sep. 2021")]
    [InlineData("2021-09-14", "es-ES", "14 de sept de 2021")]
    [InlineData("2021-09-14", "hu-HU", "2021. szept. 14.")]
    [InlineData("2021-09-14", "ja-JP", "2021年9月14日")]
    [InlineData("2021-09", "ja-JP", "2021年9月")]
    [InlineData("2021", "ja-JP", "2021")]
    [InlineData("2021-09-14", "th-TH", "14 ก.ย. 2021")]
    [InlineData("2021-09-14", "ar-SA", "\u206814 سبتمبر 2021\u2069")]
    [InlineData("2021-09-14", "fa-IR", "\u20682021 سپتامبر 14\u2069")]
    public void TheKnownPartsInTheSystemsLanguage(string date, string culture, string expected) => Assert.Equal(expected, Text(date, culture));

    [Theory]
    [InlineData("2021-09-14", "en-GB", "14 September 2021")]
    [InlineData("2021-09", "en-GB", "September 2021")]
    [InlineData("2021-09-14", "de-DE", "14. September 2021")]
    public void TheFullMonthForScreenReaders(string date, string culture, string expected) => Assert.Equal(expected, Text(date, culture, fullMonth: true));

    /// <summary>14 September 2021 was a Tuesday.</summary>
    [Fact]
    public void EveryCultureWritesTheDayAndTheYearWithoutTheWeekday()
    {
        foreach (var culture in CultureInfo.GetCultures(CultureTypes.AllCultures))
        {
            var day = ReleaseDate.Parse("2021-09-14")!.Text(culture);
            Assert.True(day.Contains("14") && day.Contains("2021"), $"{culture.Name}: {day}");
            if (culture.Name.Length > 0)
                Assert.False(day.Contains(culture.DateTimeFormat.GetDayName(DayOfWeek.Tuesday)), $"{culture.Name}: {day}");
            var month = ReleaseDate.Parse("2021-09")!.Text(culture);
            Assert.All([day, month], t => Assert.Equal(t.Trim('\u2068', '\u2069').Trim(), t.Trim('\u2068', '\u2069')));
            Assert.True(month.Contains("2021") && !month.Contains("01"), $"{culture.Name}: {month}");
        }
    }

    [Fact]
    public void ADateThatCantBeReadGivesTheYear()
    {
        foreach (var bad in new[] { null, "", "21", "2021-", "2021-5", "2021-13", "2021-00", "2021-02-30", "2021-05-00", "2021-05-14T10:00:00", "2021/05/14", "20210514", "-2021", "0000", "abcd", "٢٠٢١" })
        {
            Assert.Null(ReleaseDate.Parse(bad));
            Assert.Equal(new ReleaseDate(1999), ReleaseDate.Of(Album(bad, 1999)));
        }
        Assert.Equal(new ReleaseDate(2020, 2, 29), ReleaseDate.Parse("2020-02-29"));
        Assert.Equal(new ReleaseDate(2021), ReleaseDate.Of(Album("2021", 0)));
        Assert.Null(ReleaseDate.Of(Album(null, 0)));
    }

    [AvaloniaFact]
    public async Task TheAlbumPageShowsTheDateAndSaysTheFullMonth()
    {
        var before = SystemCulture.Current;
        SystemCulture.Current = CultureInfo.GetCultureInfo("en-US");
        try
        {
            var root = Path.Combine(TestTemp.Root, "coral-release-date", Guid.NewGuid().ToString("N"));
            var api = Make.Api();
            var store = new DownloadStore(() => api, Path.Combine(root, "music"), root, new FakeFiles());
            var shell = (await ViewShell.Create(api, name: "release-date", preferences: new PreferencesStore(Path.Combine(root, "p")), downloads: store)).Shell;
            var id = Guid.NewGuid();
            api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Album("2021-09-14", 2021, id)));
            var page = new AlbumPageViewModel(shell, id);
            var window = new Window { Width = 1200, Height = 800, Content = new AlbumView { DataContext = page } };
            window.Show();
            await page.EnsureLoaded();
            Dispatcher.UIThread.RunJobs();

            var details = window.GetVisualDescendants().OfType<SpokenText>().Single();
            string? Spoken() => ControlAutomationPeer.CreatePeerForElement(details).GetName();
            Assert.Equal("Sep 14, 2021 · 2 tracks · 6 min", details.Text);
            Assert.Equal("September 14, 2021 · 2 tracks · 6 min", Spoken());

            shell.Offline = true;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Sep 14, 2021 · 0 of 2 tracks downloaded", details.Text);
            Assert.Equal("September 14, 2021 · 0 of 2 tracks downloaded", Spoken());
            window.Close();
        }
        finally
        {
            SystemCulture.Current = before;
        }
    }

    [AvaloniaTheory]
    [InlineData("Ambient", false)]
    [InlineData("Contemporary Electronic Music and Experimental Soundscapes from the North", true)]
    public async Task ALongGenreGetsShorterAndTheRestStaysWhole(string genre, bool shortened)
    {
        var api = Make.Api();
        var shell = (await ViewShell.Create(api, name: "release-date-genre")).Shell;
        var id = Guid.NewGuid();
        api.Album(id, Arg.Any<CancellationToken>()).Returns(Task.FromResult(Album("2021-05-14", 2021, id, genre)));
        var page = new AlbumPageViewModel(shell, id);
        // The room the page has in the smallest window
        var window = new Window { Width = 692, Height = 640, Content = new AlbumView { DataContext = page } };
        window.Show();
        await page.EnsureLoaded();
        Dispatcher.UIThread.RunJobs();

        var rest = window.GetVisualDescendants().OfType<SpokenText>().Single();
        var line = (DockPanel)rest.Parent!;
        var first = line.Children.OfType<TextBlock>().Single(t => t is not SpokenText);
        Assert.Equal(genre, first.Text);
        Assert.Equal(page.Details, first.Text + rest.Text);
        Assert.StartsWith($"{genre} · ", ControlAutomationPeer.CreatePeerForElement(rest).GetName());
        Assert.Equal(shortened, first.TextLayout.TextLines[0].HasCollapsed);
        Assert.False(rest.TextLayout.TextLines[0].HasCollapsed);
        Assert.True(rest.Bounds.Width >= rest.TextLayout.WidthIncludingTrailingWhitespace - 1);
        Assert.Equal(first.Bounds.Right, rest.Bounds.Left, 1.0);
        Assert.True(line.Bounds.Right <= ((Control)line.Parent!).Bounds.Width + 0.5);
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            Avalonia.Headless.HeadlessWindowExtensions.CaptureRenderedFrame(window)?.Save(Path.Combine(dir, $"genre-{(shortened ? "long" : "short")}.png"));
        window.Close();
    }
}
