using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>The Mixes page and an artist's mixes. All names are made up.</summary>
[Collection(nameof(Snapshots))]
public class MixesPageTests
{
    private static readonly SimpleArtistDto Marlo = new() { Id = Guid.NewGuid(), Name = "Marlo Vance", Favorited = false };

    private static TrackDto Mix(string title, int seconds, int added, string album, SimpleArtistDto? by = null, int albumTracks = 1) => new()
    {
        Id = Guid.NewGuid(), Title = title, DurationInSeconds = seconds, TrackNumber = 1, DiscNumber = 1, Genres = [], Favorited = false,
        Format = new AudioFormatDto { SampleRate = 44100, Bitrate = 320 },
        Artists = [new ArtistWithRoleDto { Id = by?.Id ?? Guid.NewGuid(), Name = by?.Name ?? "Odd Lantern", Favorited = false, Role = ArtistRole.Main }],
        Album = new SimpleAlbumDto
        {
            Id = Guid.NewGuid(), Name = album, Artists = by is null ? [] : [by], Type = AlbumType.Album, ReleaseYear = added, TrackCount = albumTracks,
            CreatedAt = new DateTimeOffset(added, 1, 1, 0, 0, 0, TimeSpan.Zero), Favorited = false,
        },
    };

    private readonly TrackDto _ferry = Mix("Night Ferry Mix", 3587, 2024, "Night Ferry", Marlo), _harbour = Mix("Harbour Radio 014", 7600, 2020, "Harbour Radio",
        new SimpleArtistDto { Id = Guid.NewGuid(), Name = string.Join(" & ", Enumerable.Repeat("The Very Long Company", 12)), Favorited = false }),
        _winter = Mix("Winter Sessions", 5000, 2025, "Tin Roof Rain", Marlo, albumTracks: 9);
    private readonly ICoralApi _api = Make.Api();
    private List<TrackDto> _mixes;
    private MixState _state = MixState.Ready;

    public MixesPageTests()
    {
        _mixes = [_harbour, _winter, _ferry];
        _api.MixTracks(Arg.Any<CancellationToken>()).Returns(_ => _mixes.ToList());
        _api.Mixes(Arg.Any<CancellationToken>()).Returns(_ => new MixListDto
        {
            Mixes = [new MixSummaryDto { TrackId = _harbour.Id, State = _state }], Suggested = [], InMixes = _mixes.Select(m => m.Id).ToList(),
        });
        MixTuneDto Tune(string? title) => new() { Id = Guid.NewGuid(), Start = 0, End = 100, Title = title, Maybe = false, Over = false, ByUser = false, Matches = [] };
        _api.Mix(_harbour.Id, Arg.Any<CancellationToken>()).Returns(_ => new MixDto { Track = _harbour, State = _state, Revision = 1, Edited = false, Tunes = [Tune("Slack Water"), Tune(null)] });
        _api.MarkMixes(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            var id = call.Arg<IReadOnlyList<Guid>>().Single();
            _mixes = call.Arg<bool>() ? [.. _mixes, new[] { _ferry, _harbour, _winter }.Single(m => m.Id == id)] : _mixes.Where(m => m.Id != id).ToList();
            return Task.CompletedTask;
        });
        _api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new PlayedTrackDtoPaginatedQuery { AvailableRecords = 0, TotalRecords = 0, ResultCount = 0, Data = [] });
        _api.Artist(Marlo.Id, Arg.Any<CancellationToken>()).Returns(new ArtistDto
        {
            Id = Marlo.Id, Name = Marlo.Name, Favorited = false, Releases = [_ferry.Album, _winter.Album], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
    }

    private async Task<ViewShell> Start()
    {
        var ui = await ViewShell.Create(_api, name: "mixes");
        await ui.Shell.LoadMixes();
        return ui;
    }

    private static async Task<T> Page<T>(ViewShell ui, Action open) where T : PageViewModel
    {
        open();
        var page = Assert.IsType<T>(ui.Shell.CurrentPage);
        await Until(() => !page.IsLoading);
        return page;
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 250 && !done(); i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            await Task.Delay(20);
        }
        Assert.True(done());
    }

    private static IEnumerable<string> Titles(MixesPageViewModel page) => page.Rows.Select(r => r.Title);

    [AvaloniaFact]
    public async Task SortFindAndThePillsPickTheMixes()
    {
        var ui = await Start();
        var page = await Page<MixesPageViewModel>(ui, () => ui.Shell.GoMixesCommand.Execute(null));
        Assert.Equal("3 mixes", page.CountLine);
        Assert.Equal(["Winter Sessions", "Night Ferry Mix", "Harbour Radio 014"], Titles(page));
        page.Sort = "Longest";
        Assert.Equal(["Harbour Radio 014", "Winter Sessions", "Night Ferry Mix"], Titles(page));
        page.Find = "roof";
        Assert.Equal(["Winter Sessions"], Titles(page));
        page.Find = "";
        page.Filters[1].PickCommand.Execute(null);
        Assert.Equal(["Harbour Radio 014"], Titles(page));
    }

    [AvaloniaFact]
    public async Task ARowTellsOfItsTracklist_AndALongArtistNeverHidesIt()
    {
        var ui = await Start();
        var page = await Page<MixesPageViewModel>(ui, () => ui.Shell.GoMixesCommand.Execute(null));
        var row = page.Rows.Single(r => r.Title == "Harbour Radio 014");
        await Until(() => row.MixLink!.Name == "1 of 2 tracks known");
        Assert.Equal("Make a tracklist", page.Rows[0].MixLink!.Name);
        var window = ui.Window(1100, 700);
        try
        {
            await Shot(window, "mixes");
            var link = window.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "1 of 2 tracks known" && t.IsEffectivelyVisible);
            Assert.False(link.TextLayout.TextLines[0].HasCollapsed);
            Assert.True(link.TranslatePoint(new Point(link.Bounds.Width, 0), window)!.Value.X < 1060);
        }
        finally
        {
            window.Close();
        }

        _state = MixState.Searching;
        await ui.Shell.MixChanged(_harbour.Id);
        Assert.Equal("Finding the tracks", row.MixLink!.Name);
        row.MixLink.OpenCommand.Execute(null);
        Assert.Equal(_harbour.Id, Assert.IsType<MixPageViewModel>(ui.Shell.CurrentPage).Id);
    }

    [AvaloniaFact]
    public async Task AMixLeavesMixes_AndUndoBringsItBack()
    {
        var ui = await Start();
        var page = await Page<MixesPageViewModel>(ui, () => ui.Shell.GoMixesCommand.Execute(null));
        ui.Shell.MenuFor(page.Rows[0])!.Single(m => m.Label == "Remove from Mixes").Pick!();
        await Until(() => page.Rows.Count == 2);
        Assert.Equal(("Removed from Mixes", "2 mixes"), (ui.Shell.Toast!.Text, page.CountLine));
        Assert.Contains(ui.Shell.TrackMenu(new TrackTarget(_winter.Simple())), m => m.Label == "Add to Mixes");
        Assert.DoesNotContain(ui.Shell.TrackMenu(new TrackTarget(Make.Track("Slack Water"))), m => m.Label.Contains("Mixes"));
        await ui.Shell.Toast.UndoAction!();
        await Until(() => page.Rows.Count == 3);
    }

    [AvaloniaFact]
    public async Task AnArtistsMixesComeLast_AndAReleaseOfOnlyMixesShowsOnlyThere()
    {
        var ui = await Start();
        var page = await Page<ArtistPageViewModel>(ui, () => ui.Shell.OpenArtist(Marlo.Id, Marlo.Name));
        Assert.Equal(["All", "Albums", "Mixes"], page.Filters.Select(f => f.Title));
        Assert.Equal(["Albums", "Mixes"], page.Releases.Select(r => r.Title));
        Assert.Equal(["Tin Roof Rain"], page.Releases[0].Rows.OfType<ReleaseTracksViewModel>().Select(r => r.Title));
        Assert.Equal(["Winter Sessions", "Night Ferry Mix"], Assert.IsType<MixRows>(page.Releases[1].Rows.Single()).Rows.Select(r => r.Title));
        page.Filters[2].PickCommand.Execute(null);
        var window = ui.Window(1100, 700);
        try
        {
            await Shot(window, "artist-mixes-list");
            page.ListView = false;
            await Shot(window, "artist-mixes-grid");
        }
        finally
        {
            window.Close();
        }
        var card = page.Releases.Single().Rows.OfType<ArtistCardRow>().Single().Cards[1];
        Assert.Equal(("Night Ferry Mix", "59 min"), (card.Title, card.Subtitle));
        await ui.Shell.PlayFromStart(card.Target!);
        Assert.Equal(_ferry.Id, ui.Player.Current!.Track.Id);
        card.OpenCommand.Execute(null);
        Assert.IsType<AlbumPageViewModel>(ui.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task TheMixPagesArtistOpens()
    {
        var ui = await Start();
        var page = await Page<MixPageViewModel>(ui, () => ui.Shell.OpenMix(_harbour.Id));
        page.OpenArtistCommand.Execute(null);
        Assert.Equal(_harbour.Artists[0].Id, Assert.IsType<ArtistPageViewModel>(ui.Shell.CurrentPage).Id);
    }

    private static async Task Shot(Window window, string name)
    {
        var end = DateTime.UtcNow.AddMilliseconds(400);
        await Until(() => DateTime.UtcNow > end);
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }
}
