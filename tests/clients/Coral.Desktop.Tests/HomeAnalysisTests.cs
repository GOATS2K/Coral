using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Home's card for the first sound analysis, and the time left in Settings › Sound analysis.</summary>
[Collection(nameof(Snapshots))]
public class HomeAnalysisTests
{
    private static SoundAnalysisStatusDto Status(int analysed, int remaining, bool? analysing = null, int? secondsLeft = null) => new()
    {
        TotalTracks = analysed + remaining, AnalysedTracks = analysed, FailedTracks = 0, RemainingTracks = remaining,
        Analysing = analysing ?? remaining > 0, SecondsLeft = secondsLeft, MaxConcurrentInstances = 2, CpuCores = 4,
    };

    private static SimpleAlbumDto Album(string name) => new()
    {
        Id = Guid.NewGuid(), Name = name, Artists = [], ReleaseYear = 2020, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false,
    };

    /// <summary>An admin's API with one album, whose sound analysis status is <paramref name="status"/>'s value.</summary>
    private static ICoralApi Api(Func<SoundAnalysisStatusDto> status, bool admin = true)
    {
        var api = Make.Api(admin);
        IReadOnlyList<SimpleAlbumDto> albums = [Album("First")];
        api.RecentlyAddedAlbums(Arg.Any<CancellationToken>()).Returns(_ => albums);
        api.MostPlayedAlbums(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleAlbumDto>>([]));
        api.AlbumRecommendations(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        api.AllAlbums(Arg.Any<CancellationToken>()).Returns(_ => albums);
        api.RecentlyPlayed(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<RecentlyPlayedDto>>([]));
        api.SoundAnalysis(Arg.Any<CancellationToken>()).Returns(_ => status());
        api.Gpu(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult(Gpus.Status(GpuStateDto.None)));
        return api;
    }

    private static Task Until(Func<bool> done) => ServerModeViewTests.Pump(done, TimeSpan.FromSeconds(5));

    private static PreferencesStore Prefs() => new(Path.Combine(TestTemp.Root, "home-analysis", Guid.NewGuid().ToString("N")));

    private static async Task<HomePageViewModel> Home(ViewShell ui)
    {
        ui.Shell.GoHomeCommand.Execute(null);
        var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
        await Until(() => !home.IsLoading && home.Sections.Count > 0 && home.Analysis is not null);
        return home;
    }

    /// <summary>The card's two lines as drawn.</summary>
    private static List<string> CardLines(Window window) => window.GetVisualDescendants().OfType<Border>()
        .Where(b => b.IsEffectivelyVisible && b.Classes.Contains("offline"))
        .SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>()).Select(t => t.Text ?? "").ToList();

    [AvaloniaFact]
    public async Task AFirstAnalysisShowsTheCardUntilItIsHidden()
    {
        var status = Status(6_200, 20_800, secondsLeft: 9_900);
        var prefs = Prefs();
        var ui = await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: prefs);
        var window = ui.Window();
        try
        {
            var home = await Home(ui);
            await Until(() => CardLines(window).Count > 0);
            Assert.Equal(["Your music is ready to play.", "Coral is finding music that sounds alike · About 2 h 45 min left"], CardLines(window));
            Assert.Equal(6_200 / 27_000.0, home.AnalysisFraction, 6);

            status = Status(6_200, 20_800);
            home.HideAnalysisCommand.Execute(null);
            Assert.False(home.ShowAnalysisCard);
            await Until(() => CardLines(window).Count == 0);
            Assert.Empty(CardLines(window));
        }
        finally
        {
            window.Close();
        }

        // Closed for good: another start on this computer shows no card.
        var again = await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: prefs);
        var home2 = await Home(again);
        Assert.False(home2.ShowAnalysisCard);
    }

    [AvaloniaFact]
    public async Task TheRowsDontWaitForTheAnalysisStatus()
    {
        var held = new TaskCompletionSource<SoundAnalysisStatusDto>();
        var api = Api(() => Status(0, 27_000));
        api.SoundAnalysis(Arg.Any<CancellationToken>()).Returns(_ => held.Task);
        var ui = await ViewShell.Create(api, name: "home-analysis", preferences: Prefs());
        ui.Shell.GoHomeCommand.Execute(null);
        var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
        await Until(() => !home.IsLoading && home.Sections.Count > 0);
        Assert.Equal("Recently added", home.Sections[0].Title);
        Assert.False(home.ShowAnalysisCard);

        held.SetResult(Status(0, 27_000));
        await Until(() => home.ShowAnalysisCard);
        Assert.True(home.ShowAnalysisCard);
    }

    [AvaloniaFact]
    public async Task AnIdleHomeAsksNothingAndAScanThatSavesTracksBringsTheCard()
    {
        HomePageViewModel.AnalysisPoll = TimeSpan.FromMilliseconds(20);
        try
        {
            // Every track is analysed: one read on load, then none while Home stays open.
            var reads = 0;
            var status = Status(9, 0);
            var ui = await ViewShell.Create(Api(() => { reads++; return status; }), name: "home-analysis", preferences: Prefs());
            var home = await Home(ui);
            await ServerModeViewTests.Pump(() => reads > 1, TimeSpan.FromMilliseconds(300));
            Assert.Equal(1, reads);
            Assert.False(home.ShowAnalysisCard);

            // A folder was added: its scan saves tracks, and Home reads the status again.
            status = Status(110, 490);
            var scan = new ScanProgress(Guid.NewGuid()) { Counted = true, ExpectedTracks = 600, TracksAdded = 50, BatchesSaved = 1 };
            ui.Shell.ScanMoved(scan);
            await Until(() => home.Analysis?.AnalysedTracks == 110);
            // Every track is saved: the scan card goes and the analysis card comes.
            ui.Shell.ScanMoved(scan with { IndexingDone = true, TracksAdded = 600 });
            await Until(() => home.ShowAnalysisCard);
            Assert.Equal("Coral is finding music that sounds alike · 110 of 600", home.AnalysisCardLine);
            // Tracks wait: the reads go on.
            status = Status(150, 450);
            await Until(() => home.Analysis?.AnalysedTracks == 150);
            Assert.Equal("Coral is finding music that sounds alike · 150 of 600", home.AnalysisCardLine);
            ui.Shell.GoAlbumsCommand.Execute(null);
        }
        finally
        {
            HomePageViewModel.AnalysisPoll = TimeSpan.FromSeconds(10);
        }
    }

    [AvaloniaFact]
    public async Task UntilTheTimeIsKnownTheCardCounts()
    {
        var ui = await ViewShell.Create(Api(() => Status(120, 26_880)), name: "home-analysis", preferences: Prefs());
        var home = await Home(ui);
        Assert.True(home.ShowAnalysisCard);
        Assert.Equal($"Coral is finding music that sounds alike · 120 of {27_000:N0}", home.AnalysisCardLine);
    }

    [AvaloniaTheory]
    [InlineData(27_000, 40, true)] // a few new tracks
    [InlineData(27_000, 2_000, true)] // a new folder on a big library
    [InlineData(0, 27_000, false)] // analysis can't run
    public async Task NoCardOutsideAFirstAnalysis(int analysed, int remaining, bool analysing)
    {
        var ui = await ViewShell.Create(Api(() => Status(analysed, remaining, analysing)), name: "home-analysis", preferences: Prefs());
        var home = await Home(ui);
        Assert.False(home.ShowAnalysisCard);
    }

    [AvaloniaFact]
    public async Task OnlyAdminsSeeIt()
    {
        var api = Api(() => Status(0, 27_000), admin: false);
        var ui = await ViewShell.Create(api, name: "home-analysis", preferences: Prefs());
        ui.Shell.GoHomeCommand.Execute(null);
        var home = Assert.IsType<HomePageViewModel>(ui.Shell.CurrentPage);
        await Until(() => !home.IsLoading && home.Sections.Count > 0);
        Assert.False(home.ShowAnalysisCard);
        await api.DidNotReceive().SoundAnalysis(Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task OnceShownItStaysPastHalfwayAfterARestartAndGoesWhenTheRunEnds()
    {
        var status = Status(100, 26_900);
        var prefs = Prefs();
        var first = await Home(await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: prefs));
        Assert.True(first.ShowAnalysisCard);

        status = Status(20_000, 7_000);
        var later = await Home(await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: prefs));
        Assert.True(later.ShowAnalysisCard);

        status = Status(27_000, 0);
        var done = await Home(await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: prefs));
        Assert.False(done.ShowAnalysisCard);

        // The run ended, so the next one past its halfway point starts from the first rule.
        status = Status(20_000, 7_000);
        var next = await Home(await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: prefs));
        Assert.False(next.ShowAnalysisCard);
    }

    [AvaloniaFact]
    public async Task ItStaysThroughAShortPauseAndGoesAfterAMinute()
    {
        var clock = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        HomePageViewModel.Clock = clock;
        HomePageViewModel.AnalysisPoll = TimeSpan.FromMilliseconds(20);
        try
        {
            var status = Status(100, 26_900);
            var ui = await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: Prefs());
            var home = await Home(ui);
            Assert.True(home.ShowAnalysisCard);

            status = Status(150, 26_850, analysing: false);
            await Until(() => home.Analysis?.AnalysedTracks == 150);
            Assert.True(home.ShowAnalysisCard);

            clock.Advance(TimeSpan.FromSeconds(61));
            await Until(() => !home.ShowAnalysisCard);
            Assert.False(home.ShowAnalysisCard);

            status = Status(200, 26_800);
            await Until(() => home.ShowAnalysisCard);
            Assert.True(home.ShowAnalysisCard);
            ui.Shell.GoAlbumsCommand.Execute(null);
        }
        finally
        {
            HomePageViewModel.Clock = TimeProvider.System;
            HomePageViewModel.AnalysisPoll = TimeSpan.FromSeconds(10);
        }
    }

    [AvaloniaFact]
    public async Task NeverWithTheScanCard()
    {
        var ui = await ViewShell.Create(Api(() => Status(0, 27_000)), name: "home-analysis", preferences: Prefs());
        var home = await Home(ui);
        Assert.True(home.ShowAnalysisCard);
        var changes = new List<string?>();
        home.PropertyChanged += (_, e) => changes.Add(e.PropertyName);
        ui.Shell.Scans.Moved(new ScanProgress(Guid.NewGuid(), Counted: true, ExpectedTracks: 100, TracksAdded: 10));
        await Until(() => ui.Shell.Scans.Line is not null);
        Assert.False(home.ShowAnalysisCard);
        Assert.Contains(nameof(HomePageViewModel.ShowAnalysisCard), changes);
    }

    [AvaloniaFact]
    public async Task SettingsShowsTheTimeLeftOnceItIsKnown()
    {
        var status = Status(6_200, 20_800);
        var ui = await ViewShell.Create(Api(() => status), name: "home-analysis", preferences: Prefs());
        var page = new SoundAnalysisPageViewModel(ui.Shell);
        ui.Shell.Navigate(page);
        await Until(() => !page.IsLoading && page.Status is not null);
        Assert.Null(page.TimeLeft);
        status = Status(6_200, 20_800, secondsLeft: 9_900);
        var again = new SoundAnalysisPageViewModel(ui.Shell);
        ui.Shell.Navigate(again);
        await Until(() => !again.IsLoading && again.Status is not null);
        Assert.Equal("About 2 h 45 min left", again.TimeLeft);
    }
}
