using System.Net;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;
using Coral.Desktop.Views;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>A mix's tracklist: the player goes from tune to tune, and the page and dialogs change it. All names are made up.</summary>
[Collection(nameof(Snapshots))]
public class MixTests
{
    private static TrackDto Track(string title, string artist, int seconds = 280)
    {
        var t = Make.Track(title, artist: artist, seconds: seconds);
        return new TrackDto
        {
            Id = t.Id, Title = title, DurationInSeconds = seconds, TrackNumber = 1, DiscNumber = 1, SortIndex = 0, Artists = t.Artists, Genres = [], Favorited = false,
            Format = t.Format, Album = new SimpleAlbumDto { Id = t.Album.Id, Name = $"{title} EP", Artists = [], Type = AlbumType.Album, ReleaseYear = 2025, CreatedAt = DateTimeOffset.UnixEpoch, Favorited = false },
        };
    }

    private static MixTuneDto Tune(int start, TrackDto? track = null) => new()
    {
        Id = Guid.NewGuid(), Start = start, End = start + 200, Track = track, Title = track?.Title, Maybe = false, Over = false, ByUser = false, Matches = track is null ? [] : [track],
    };

    private readonly TrackDto _harbour = Track("Slow Harbour", "Odd Lantern"), _rain = Track("Tin Roof Rain", "Vesper Loop"), _tide = Track("Second Tide", "Hollow Fen"),
        _pier = Track("Under the Pier", "Tallow"), _water = Track("Slack Water", "Ines Corrie"), _next = Track("Last Boat", "North Quay");

    private MixDto _mix;
    private readonly FakeEngine _engine = new();
    private readonly ICoralApi _api = Make.Api();
    private MixTunesUpdateDto? _saved;

    public MixTests()
    {
        _mix = new MixDto
        {
            Track = Track("Night Ferry Mix", "Marlo Vance", 3587), State = MixState.Ready, Revision = 1, Edited = false,
            Tunes =
            [
                Tune(0, _harbour), Tune(214, _rain), Tune(214) with { Title = "Paper Engine (Acapella)", Artist = "Kite Theory", Over = true }, Tune(655),
                Tune(1072, _tide) with { Maybe = true, Matches = [_tide, _pier, _water], End = 1300 }, Tune(1300, _pier) with { Maybe = true },
            ],
        };
        _api.Mixes(Arg.Any<CancellationToken>()).Returns(_ => new MixListDto { Mixes = [new MixSummaryDto { TrackId = _mix.Track.Id, State = _mix.State }], Suggested = [], InMixes = [_mix.Track.Id] });
        _api.Mix(_mix.Track.Id, Arg.Any<CancellationToken>()).Returns(_ => _mix);
        // As the server: an old revision is refused
        _api.SaveTunes(_mix.Track.Id, Arg.Any<MixTunesUpdateDto>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _saved = call.Arg<MixTunesUpdateDto>();
            if (_saved.Revision != _mix.Revision) throw new CoralApiException(new ApiError { Error = "The tracklist changed. Try again." }, HttpStatusCode.Conflict);
            TrackDto[] library = [_harbour, _rain, _tide, _pier, _water];
            _mix = _mix with
            {
                Revision = _mix.Revision + 1, Edited = true,
                Tunes = _saved.Tunes.Select(t => Tune(t.Start) with
                {
                    Id = t.Id ?? Guid.NewGuid(), Track = library.FirstOrDefault(l => l.Id == t.TrackId), Artist = t.Artist,
                    Title = library.FirstOrDefault(l => l.Id == t.TrackId)?.Title ?? t.Title, Maybe = t.Maybe, Over = t.Over,
                    Matches = library.Where(l => t.Matches!.Contains(l.Id)).ToList(),
                }).ToList(),
            };
            return _mix;
        });
    }

    private async Task<ViewShell> Playing(double at)
    {
        var ui = await ViewShell.Create(_api, engine: _engine, name: "mix");
        await ui.Shell.LoadMixes();
        ui.Player.Play([new QueueItem(_mix.Track.Simple(), null), new QueueItem(_next.Simple(), null)]);
        await Until(() => ui.Player.Mix is not null);
        ui.Player.Position = at;
        return ui;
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

    private static string Lines(MixDto mix) => string.Join("; ", mix.Tunes.Select(t => t.Name() + (t.Maybe ? "?" : "")));

    [AvaloniaFact]
    public async Task ThePlayer_ShowsTheTuneOfTheMoment_AndTheMixStays()
    {
        var ui = await Playing(100);
        var now = ui.Shell.NowPlaying;
        Assert.Equal(("Slow Harbour", "Odd Lantern · Night Ferry Mix"), (now.Title, now.Artist));
        Assert.True(now.ShowsTracklist);
        Assert.Equal(4, now.Marks!.Count);
        // One played over it ("w/") doesn't take its place
        ui.Player.Position = 220;
        Assert.Equal("Tin Roof Rain", now.Title);
        ui.Player.Position = 700;
        Assert.Equal(("ID - ID", "Night Ferry Mix"), (now.Title, now.Artist));
        Assert.Null(now.Cover);
        Assert.Equal("17:56  Second Tide · Maybe", now.TuneAt(1076.1 / 3587));
        Assert.False(now.Maybe);
        ui.Player.Position = 1080;
        Assert.True(now.Maybe);

        now.OpenPlayingFromCommand.Execute(null);
        Assert.IsType<MixPageViewModel>(ui.Shell.CurrentPage);
    }

    [AvaloniaFact]
    public async Task ThePanel_SwitchesBetweenTheTracklistAndUpNext()
    {
        var ui = await Playing(1100);
        var window = ui.Window(1280, 800);
        try
        {
            await Page(ui);
            ui.Shell.NowPlayingOpen = true;
            await Shot(window, "panel-tracklist");
            var now = ui.Shell.NowPlaying;
            Assert.Equal("Last Boat", now.AfterMix?.Title);
            Assert.True(window.GetVisualDescendants().OfType<MixPanel>().Single().IsEffectivelyVisible);

            Title("Up next").Command!.Execute(null);
            await Shot(window, "panel-up-next");
            Assert.True(window.GetVisualDescendants().OfType<NowPlayingPanel>().Single().IsEffectivelyVisible);
            // An edit or a new search of the same mix keeps the choice
            _mix = _mix with { Revision = 2 };
            await ui.Shell.MixChanged(_mix.Track.Id);
            Assert.True(now.ShowsUpNext);

            ui.Shell.NowPlayingOpen = false;
            ui.Shell.UpNextWidth = 300;
            ui.Shell.NowPlayingOpen = true;
            await Shot(window, "panel-up-next-narrow");
            Assert.Equal(17, Title("Up next").FontSize);
            Title("Tracklist").Command!.Execute(null);
            await Shot(window, "panel-tracklist-narrow");
            Assert.True(now.ShowsTracklist);

            // After the mix only Up next is left, and the next mix starts with its tracklist
            now.UpNextPicked = true;
            ui.Player.Jump(1);
            Assert.False(now.HasTracklist);
            ui.Player.Jump(0);
            await Until(() => now.HasTracklist);
            Assert.True(now.ShowsTracklist);

            Button Title(string text) => window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && b.Classes.Contains("panelTitle") && b.Content as string == text);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaTheory]
    [InlineData(100, 214)]
    [InlineData(214, 655)] // "w/" is no step
    [InlineData(1300, null)] // past the last tune the queue moves on
    public async Task Next_GoesToTheNextTune(double from, int? to)
    {
        var ui = await Playing(from);
        Assert.True(ui.Player.HasNext);
        ui.Player.Next();
        if (to is { } at) Assert.Equal(at, ui.Player.Position);
        else Assert.Equal(_next.Id, ui.Player.Current?.Track.Id);
    }

    [AvaloniaFact]
    public async Task AMixThatCantPlay_IsLeftAtOnce()
    {
        var ui = await Playing(100);
        ui.Player.Handle(_engine.Failed("loading failed"));
        Assert.NotNull(ui.Player.Error);
        ui.Player.Next();
        Assert.Equal(_next.Id, ui.Player.Current?.Track.Id);
    }

    [AvaloniaTheory]
    [InlineData(300, 214)]
    [InlineData(216, 0)] // in its first 3 seconds: the one before
    [InlineData(100, 0)]
    public async Task Previous_GoesToTheTunesStart_OrTheOneBefore(double from, int to)
    {
        var ui = await Playing(from);
        ui.Player.Previous();
        Assert.Equal((to, _mix.Track.Id), (ui.Player.Position, ui.Player.Current?.Track.Id));
    }

    [AvaloniaFact]
    public async Task ADeviceThatPlays_IsSentTheTunesTime()
    {
        var ui = await Playing(100);
        PlaybackCommandDto? sent = null;
        ui.Player.Remote = c => sent = c;
        ui.Player.Next();
        Assert.Equal((PlaybackCommandKind.Seek, 214_000), (sent!.Kind, sent.PositionMs));
    }

    private async Task<MixPageViewModel> Page(ViewShell ui)
    {
        ui.Shell.OpenMix(_mix.Track.Id);
        var page = Assert.IsType<MixPageViewModel>(ui.Shell.CurrentPage);
        await Until(() => page.Mix is not null);
        return page;
    }

    [AvaloniaFact]
    public async Task EditsAreSaved_AndUndoBringsTheLinesBack()
    {
        var ui = await Playing(0);
        var page = await Page(ui);
        var before = Lines(_mix);

        page.Tracklist.Rows[4].ChooseCommand.Execute(null);
        var dialog = Assert.IsType<PickTuneDialog>(ui.Shell.Modal);
        Assert.Equal(("Choose track", "3 matches"), (dialog.Title, dialog.MatchCount));
        dialog.Rows[1].PickCommand.Execute(null);
        await Until(() => ui.Shell.Toast is { Text: "Saved" });
        Assert.Equal("Under the Pier", _mix.Tunes[4].Name());
        Assert.Equal(3, _mix.Tunes[4].Matches.Count);
        Assert.Same(_mix, ui.Player.Mix);

        await ui.Shell.Toast!.UndoAction!();
        Assert.Equal(before, Lines(_mix));
        Assert.True(_saved is { Undo: true, Edited: false });

        // The time: the one played over it moves along
        var row = page.Tracklist.Rows[1];
        row.EditTimeCommand.Execute(null);
        row.TimeText = "04:15";
        row.Nudge(-10);
        row.SaveTime();
        await Until(() => ui.Shell.Toast is { Text: "Moved to 04:05" });
        Assert.Equal([0, 245, 245, 655, 1072, 1300], _mix.Tunes.Select(t => t.Start));

        page.Tracklist.Rows[0].Menu().Single(m => m.Label == "Change to ID - ID").Pick!();
        await Until(() => ui.Shell.Toast is { Text: "Changed to ID - ID" });
        page.Tracklist.Rows[0].Menu().Single(m => m.Label == "Remove").Pick!();
        await Until(() => ui.Shell.Toast is { Text: "Removed" });
        Assert.Equal("Tin Roof Rain; Paper Engine (Acapella); ID - ID; Second Tide?; Under the Pier?", Lines(_mix));
    }

    [AvaloniaTheory]
    [InlineData("Choose track", true)]
    [InlineData("Choose track", false)]
    [InlineData("This is right", true)]
    [InlineData("This is right", false)]
    [InlineData("Remove", true)]
    [InlineData("Remove", false)]
    public async Task AnEdit_IsForTheLineItWasOpenedOn_WhenTheListChangesMeanwhile(string item, bool gone)
    {
        var ui = await Playing(0);
        var page = await Page(ui);
        var line = _mix.Tunes[4];
        var pick = page.Tracklist.Rows[4].Menu().Single(m => m.Label == item).Pick!;
        if (item == "Choose track")
        {
            pick();
            pick = () => ((PickTuneDialog)ui.Shell.Modal!).Rows[2].PickCommand.Execute(null);
        }

        // Another device removes a line, or a search replaces them all: another line has the row now
        _mix = _mix with { Revision = _mix.Revision + 1, Tunes = _mix.Tunes.Skip(1).Select(t => gone ? t with { Id = Guid.NewGuid() } : t).ToList() };
        await ui.Shell.MixChanged(_mix.Track.Id);
        Assert.Equal("Under the Pier", page.Tracklist.Rows[4].Title);
        var before = Lines(_mix);
        pick();
        await Until(() => ui.Shell.Toast is not null);

        Assert.Null(ui.Shell.Modal);
        if (gone)
        {
            Assert.Equal("The tracklist changed. Try again.", ui.Shell.Toast!.Text);
            Assert.Null(_saved);
            Assert.Equal((before, before), (Lines(_mix), Lines(page.Mix!)));
            return;
        }
        Assert.Equal("Under the Pier?", Lines(_mix).Split("; ")[^1]);
        Assert.Equal(item switch { "Choose track" => "Slack Water", "This is right" => "Second Tide", _ => null }, _mix.Tunes.SingleOrDefault(t => t.Id == line.Id)?.Name());
        Assert.DoesNotContain(_mix.Tunes, t => t.Id == line.Id && t.Maybe);
    }

    [AvaloniaFact]
    public async Task AnImportThatMeetsAChange_KeepsItsText_AndThenWorks()
    {
        var ui = await Playing(0);
        var page = await Page(ui);
        _api.ReadTracklist(_mix.Track.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new MixImportDto { Tunes = [Tune(0, _rain), Tune(300) with { Title = "Untitled Dub" }], WithoutTime = 1 });
        page.ImportCommand.Execute(null);
        var dialog = Assert.IsType<TracklistTextDialog>(ui.Shell.Modal);
        dialog.Text = "00:00 Vesper Loop - Tin Roof Rain";
        await Until(() => dialog.ImportCommand.CanExecute(null));
        Assert.Equal("2 tracks, 1 in your library. Without a time: 1", dialog.Status);

        _mix = _mix with { Revision = 7 };
        await dialog.ImportCommand.ExecuteAsync(null);
        Assert.Equal("The tracklist changed. Try again.", dialog.Problem);
        Assert.Equal((dialog, "00:00 Vesper Loop - Tin Roof Rain"), (ui.Shell.Modal, dialog.Text));

        await dialog.ImportCommand.ExecuteAsync(null);
        Assert.Null(ui.Shell.Modal);
        Assert.Equal("Tin Roof Rain; Untitled Dub", Lines(_mix));
    }

    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)] // another device changed the list since
    public async Task Undo_WorksFromAnotherPage_WhileTheMixDoesntPlay(bool changed)
    {
        var ui = await ViewShell.Create(_api, name: "mix-undo");
        await ui.Shell.LoadMixes();
        var page = await Page(ui);
        var before = Lines(_mix);
        page.Tracklist.Rows[0].Menu().Single(m => m.Label == "Remove").Pick!();
        await Until(() => ui.Shell.Toast is { Text: "Removed" });
        ui.Shell.OpenMix(Guid.NewGuid());
        Assert.Null(ui.Player.Mix);
        var removed = Lines(_mix);
        if (changed) _mix = _mix with { Revision = _mix.Revision + 1 };

        await ui.Shell.Toast!.UndoAction!();

        Assert.True(_saved is { Undo: true });
        Assert.Equal(changed ? removed : before, Lines(_mix));
        if (changed) Assert.Equal("Couldn’t undo. The tracklist changed.", ui.Shell.Toast!.Text);
    }

    [AvaloniaFact]
    public async Task Undo_ChangesNothing_WhenTheListChangedSince()
    {
        var ui = await Playing(0);
        var page = await Page(ui);
        page.Tracklist.Rows[0].Menu().Single(m => m.Label == "Remove").Pick!();
        await Until(() => ui.Shell.Toast is { Text: "Removed" });
        // Another window removes a line too, and this one hears of it
        _mix = _mix with { Revision = _mix.Revision + 1, Tunes = _mix.Tunes.Skip(1).ToList() };
        await ui.Shell.MixChanged(_mix.Track.Id);
        var now = Lines(_mix);
        await ui.Shell.Toast!.UndoAction!();
        Assert.Equal("Couldn’t undo. The tracklist changed.", ui.Shell.Toast!.Text);
        Assert.Equal((now, now), (Lines(_mix), Lines(page.Mix!)));
    }

    [AvaloniaTheory]
    [InlineData(1, 0, "1 track, 1 in your library")]
    [InlineData(0, 3, "Without a time: 3")]
    public async Task AnImport_SaysWhatItRead(int tunes, int withoutTime, string status)
    {
        var ui = await Playing(0);
        _api.ReadTracklist(_mix.Track.Id, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new MixImportDto { Tunes = Enumerable.Repeat(Tune(0, _rain), tunes).ToList(), WithoutTime = withoutTime });
        var dialog = new TracklistTextDialog(ui.Shell, _mix.Track.Id) { Text = "Vesper Loop - Tin Roof Rain" };
        Assert.Equal("Reading…", dialog.Status);
        await Until(() => dialog.Status != "Reading…");
        Assert.Equal((status, tunes > 0), (dialog.Status, dialog.ImportCommand.CanExecute(null)));
    }

    [AvaloniaFact]
    public async Task AMaybe_IsCountedOnItsOwn() =>
        Assert.Equal("Mix · 59:47 · 3 of 6 tracks known · 2 maybe", (await Page(await Playing(0))).Details);

    [AvaloniaTheory]
    [InlineData(MixState.Searching, "Finding the tracks in this mix. This can take a few minutes.", null)]
    [InlineData(MixState.Learning, "Coral is still learning your library: 12,400 of 28,000 tracks. About 2 h 45 min left.", null)]
    [InlineData(MixState.Failed, null, "Coral can’t read this file.")]
    [InlineData(MixState.SearchFailed, null, "Couldn’t look for the tracks. Try again.")]
    public async Task TheLinesStay_InEveryState(MixState state, string? work, string? problem)
    {
        _mix = _mix with { State = state, Learning = new MixLearningDto { Done = 12_400, Total = 28_000, SecondsLeft = 9900 } };
        var page = await Page(await Playing(0));
        Assert.Equal((work, problem, 6), (page.Work, page.Problem, page.Tracklist.Rows.Count));
    }

    [AvaloniaFact]
    public async Task ATimeAfterTheHour_ShowsInFull()
    {
        _mix = _mix with { Tunes = [Tune(3600, _harbour), Tune(36_000 + 3599, _rain)] };
        var ui = await Playing(0);
        var window = ui.Window(1280, 800);
        try
        {
            await Page(ui);
            await Shot(window, "mix-hours");
            var times = window.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("tuneTime") && b.IsEffectivelyVisible)
                .Select(b => b.GetVisualDescendants().OfType<TextBlock>().Single()).ToList();
            Assert.Equal(["1:00:00", "10:59:59"], times.Select(t => t.Text));
            Assert.All(times, t => Assert.False(t.TextLayout.TextLines[0].HasCollapsed));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ThePlayerBarsMenu_MakesOrOpensTheTracklist()
    {
        var shell = (await Playing(0)).Shell;
        Assert.Contains("Go to tracklist", shell.PlayerBarMenu(_mix.Track.Simple()).Select(m => m.Label));
        Assert.DoesNotContain(shell.PlayerBarMenu(_harbour.Simple()), m => m.Label.Contains("tracklist"));

        shell.PlayerBarMenu(Track("Long Mix", "Tallow", 3600).Simple()).Single(m => m.Label == "Make a tracklist").Pick!();
        await _api.Received(1).MakeTracklists(Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>());
    }

    [AvaloniaFact]
    public async Task TheChosenMatchKeepsItsKeyAndBpmInLine()
    {
        _mix = _mix with { Tunes = [Tune(0, _harbour) with { Matches = [_rain, _harbour, _tide] }] };
        var ui = await Playing(0);
        ui.Shell.TrackInfo.ShowKey = ui.Shell.TrackInfo.ShowBpm = true;
        var window = ui.Window(1280, 800);
        try
        {
            var page = await Page(ui);
            page.Tracklist.Rows[0].ChooseCommand.Execute(null);
            await Shot(window, "mix-chosen");
            var cells = window.GetVisualDescendants().OfType<TrackCells>().Where(c => c.IsEffectivelyVisible && c.FindAncestorOfType<TracklistDialogs>() is not null)
                .Select(c => c.TranslatePoint(default, window)!.Value.X).ToList();
            Assert.Equal(3, cells.Count);
            Assert.Single(cells.Distinct());
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task TheAlbumOffersATracklist()
    {
        var album = Guid.NewGuid();
        _api.Mixes(Arg.Any<CancellationToken>()).Returns(new MixListDto { Mixes = [], Suggested = [_mix.Track.Id], InMixes = [_mix.Track.Id] });
        _api.Album(album, Arg.Any<CancellationToken>()).Returns(new AlbumDto
        {
            Id = album, Name = "Night Ferry", Artists = [], Type = AlbumType.Album, Tracks = [_mix.Track.Simple()], Genres = [], ReleaseYear = 2025, Favorited = false, CreatedAt = DateTimeOffset.UnixEpoch,
        });
        _api.RecommendationsForAlbum(album, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<AlbumRecommendationDto>>([]));
        var ui = await ViewShell.Create(_api, name: "mix-offer");
        await ui.Shell.LoadMixes();
        var window = ui.Window();
        try
        {
            ui.Shell.OpenAlbum(album);
            var page = (AlbumPageViewModel)ui.Shell.CurrentPage!;
            await Until(() => page.Offer is not null);
            await Shot(window, "mix-offer");
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "This looks like a mix." && t.IsEffectivelyVisible);
            await page.Offer!.MakeCommand.ExecuteAsync(null);
            await _api.Received().MakeTracklists(Arg.Is<IReadOnlyList<Guid>>(ids => ids.Single() == _mix.Track.Id), Arg.Any<CancellationToken>());
            Assert.IsType<MixPageViewModel>(ui.Shell.CurrentPage);

            // Back on the album while Coral looks: the card says so, until the tracklist is there
            void Serve(MixState state) => _api.Mixes(Arg.Any<CancellationToken>()).Returns(new MixListDto
            {
                Mixes = [new MixSummaryDto { TrackId = _mix.Track.Id, State = state }], Suggested = [], InMixes = [_mix.Track.Id],
            });
            Serve(MixState.Searching);
            await ui.Shell.LoadMixes();
            ui.Shell.OpenAlbum(album);
            page = (AlbumPageViewModel)ui.Shell.CurrentPage!;
            await Until(() => page.MixWork is not null);
            Assert.Null(page.Offer);
            await Shot(window, "mix-searching");
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Finding the tracks in this mix." && t.IsEffectivelyVisible);
            ui.Shell.MixMoved(_mix.Track.Id, new MixProgressDto { Percent = 45, Found = 12 });
            Assert.Equal(("12 tracks found so far.", "45% of the mix searched."), (page.MixWork?.Title, page.MixWork?.Detail));
            await Shot(window, "mix-progress");
            Serve(MixState.Ready);
            await ui.Shell.MixChanged(_mix.Track.Id);
            Assert.Equal(("Scan complete.", "3 of 6 tracks found, 2 maybe."), (page.MixWork?.Title, page.MixWork?.Detail));
            Assert.Null(ui.Shell.Toast);
            await Shot(window, "mix-done");
            page.MixWork!.HideCommand.Execute(null);
            Assert.Null(page.MixWork);

            // On another page a toast tells it, and the album's card stays until the tracklist was opened
            Serve(MixState.Searching);
            await ui.Shell.MixChanged(_mix.Track.Id);
            ui.Shell.GoHomeCommand.Execute(null);
            Serve(MixState.Ready);
            await ui.Shell.MixChanged(_mix.Track.Id);
            Assert.Equal(("Scan complete. 3 of 6 tracks found, 2 maybe", "Night Ferry Mix"), (ui.Shell.Toast?.Line, ui.Shell.Toast?.Detail));
            await Shot(window, "mix-done-toast");
            Assert.NotNull(MixWorkViewModel.For(ui.Shell, [_mix.Track.Id]));
            ui.Shell.Toast!.PillAction!();
            Assert.IsType<MixPageViewModel>(ui.Shell.CurrentPage);
            Assert.Null(MixWorkViewModel.For(ui.Shell, [_mix.Track.Id]));
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task ThePageThePanelAndTheDialogsDraw()
    {
        var ui = await Playing(1100);
        ui.Shell.TrackInfo.ShowKey = ui.Shell.TrackInfo.ShowBpm = true;
        var window = ui.Window(1280, 800);
        try
        {
            var page = await Page(ui);
            await Shot(window, "mix-page");
            var pill = window.GetVisualDescendants().OfType<Button>().Single(b => b.IsEffectivelyVisible && AutomationProperties.GetName(b) == "Maybe. 3 matches. Choose track");
            Assert.Equal("Maybe · 3 matches", pill.Content);

            ui.Shell.NowPlayingOpen = true;
            ui.Player.Position = 1101;
            await Shot(window, "mix-panel");
            var panel = window.GetVisualDescendants().OfType<MixPanel>().Single();
            Assert.True(panel.IsEffectivelyVisible);
            Assert.False(window.GetVisualDescendants().OfType<NowPlayingPanel>().Single().IsEffectivelyVisible);
            Assert.Contains(panel.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "Tallow · in 03:19");

            page.Tracklist.Rows[4].ChooseCommand.Execute(null);
            await Shot(window, "mix-choose");
            ui.Shell.Modal = new TracklistTextDialog(ui.Shell, _mix.Track.Id);
            await Shot(window, "mix-import");
            ui.Shell.Modal = new TracklistTextDialog(ui.Shell, _mix.Track.Id, "Night Ferry Mix", "00:00 Odd Lantern - Slow Harbour\n03:34 Vesper Loop - Tin Roof Rain");
            await Shot(window, "mix-export");
            ui.Shell.Modal = null;
            _mix = _mix with { State = MixState.Failed };
            await ui.Shell.MixChanged(_mix.Track.Id);
            ui.Shell.NowPlayingOpen = false;
            await Shot(window, "mix-failed");
        }
        finally
        {
            window.Close();
        }
    }

    /// <summary>Another program can hold the clipboard, as happens on Windows.</summary>
    [AvaloniaFact]
    public async Task CopyWithALockedClipboard_SaysSo_AndTheDialogStays()
    {
        var ui = await ViewShell.Create(_api, name: "mix-copy");
        var window = ui.Window();
        Exception? escaped = null;
        void Seen(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            escaped = e.Exception;
        }
        Dispatcher.UIThread.UnhandledException += Seen;
        try
        {
            var dialog = new TracklistTextDialog(ui.Shell, _mix.Track.Id, "Night Ferry Mix", "00:00 Odd Lantern - Slow Harbour");
            ui.Shell.Modal = dialog;
            await Until(() => window.GetVisualDescendants().OfType<TracklistDialogs>().Any(d => d.IsEffectivelyVisible));
            var view = window.GetVisualDescendants().OfType<TracklistDialogs>().Single(d => d.IsEffectivelyVisible);
            var asked = 0;
            view.ClipboardOf = _ =>
            {
                asked++;
                throw new System.Runtime.InteropServices.COMException("OpenClipboard failed", unchecked((int)0x800401D0));
            };
            var copy = view.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "Copy");

            copy.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            await Until(() => ui.Shell.Toast is not null);

            Assert.Equal((1, "Something went wrong."), (asked, ui.Shell.Toast!.Text));
            Assert.False(dialog.Copied);
            Assert.Same(dialog, ui.Shell.Modal);
            Assert.Null(escaped);
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Seen;
            window.Close();
        }
    }

    private static async Task Shot(Window window, string name)
    {
        var end = DateTime.UtcNow.AddMilliseconds(400);
        await Until(() => DateTime.UtcNow > end);
        if (Environment.GetEnvironmentVariable("CORAL_VIEW_OUT") is { Length: > 0 } dir)
            window.CaptureRenderedFrame()?.Save(Path.Combine(dir, name + ".png"));
    }
}
