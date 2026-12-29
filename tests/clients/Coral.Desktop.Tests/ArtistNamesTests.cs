using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Artist merge and never-split names.</summary>
public class ArtistNamesTests
{
    private readonly ShellViewModel _shell;
    private readonly FakeTimeProvider _time = new();
    private readonly ICoralApi _api = Make.Api();

    public ArtistNamesTests()
    {
        var player = new Player(new FakeEngine(), () => _shell?.Api, _time) { Autoplay = false };
        _shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-names-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    private static NamedArtist A(string name, int releases) => new(Guid.NewGuid(), name, releases);
    private static SpellingSuggestion Spelling(IReadOnlyList<NamedArtist> artists) => new("spelling:" + Guid.NewGuid(), artists, artists.Sum(a => a.ReleaseCount));

    private static readonly NamedArtist Pola = A("Pola", 6), Bryson = A("Bryson", 4), PolaAnd = A("Pola and Bryson", 1);

    private static TogetherSuggestion Duo(NamedArtist? other = null) => new("together:" + Guid.NewGuid(), "Pola & Bryson", 84, [Pola, Bryson], other);

    private static ArtistNameRule Rule(ArtistNameRuleKind kind, string name, IReadOnlyList<string> also, int day) =>
        new(Guid.NewGuid(), kind, name, also, new DateTimeOffset(2026, 12, day, 12, 0, 0, TimeSpan.Zero));

    [Fact]
    public async Task ThePageListsSuggestionsTheLatestThreeMergesAndKeptApartBehindShow()
    {
        _api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames(
            [Spelling([A("L-side", 1), A("L-Side", 3), A("L-Side ", 1)])],
            [Duo(PolaAnd), new TogetherSuggestion("together:" + Guid.NewGuid(), "Madlib & Freddie Gibbs", 32, [], null)],
            [
                Rule(ArtistNameRuleKind.NeverSplit, "Chase & Status", ["Chase", "Status"], 4),
                Rule(ArtistNameRuleKind.Merge, "DJ Marky", ["Dj Marky"], 5),
                Rule(ArtistNameRuleKind.Merge, "SCAR", ["Scar"], 3),
                Rule(ArtistNameRuleKind.Merge, "Old", ["old"], 1),
                Rule(ArtistNameRuleKind.KeptApart, "Kano", ["KANO"], 2),
            ]));
        var page = new ArtistNamesPageViewModel(_shell);
        await page.EnsureLoaded();

        Assert.Equal("Manage artists", page.Heading);
        Assert.Equal("Coral found artists you can merge.", page.Intro);
        Assert.Equal("L-Side · L-side · L-Side ", page.Spellings[0].Names);
        Assert.Equal("5 releases", page.Spellings[0].Detail);
        Assert.Equal("Credited together on 84 tracks", page.Together[0].Detail);
        Assert.Equal(["DJ Marky", "Chase & Status", "SCAR"], page.Merged.Select(d => d.Name));
        Assert.Equal("From Dj Marky · 5 Dec", page.Merged[0].Detail);
        Assert.Equal("From Chase and Status · 4 Dec", page.Merged[1].Detail);
        Assert.Equal("Show all 4", page.MergedToggle);
        page.ToggleMergedCommand.Execute(null);
        Assert.Equal(4, page.Merged.Count);
        Assert.Equal("Show fewer", page.MergedToggle);

        Assert.Equal("1 group kept apart ·", page.KeptApartLine);
        Assert.Empty(page.KeptApart);
        page.ToggleKeptApartCommand.Execute(null);
        Assert.Equal("Hide", page.KeptApartToggle);
        Assert.Equal("Kano · KANO", page.KeptApart.Single().Name);
        Assert.Equal("2 Dec", page.KeptApart.Single().Detail);
    }

    [Fact]
    public async Task WithNoSuggestionsOnlyTheMergeOthersRowShows()
    {
        _api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames([], [], []));
        var page = new ArtistNamesPageViewModel(_shell);
        await page.EnsureLoaded();
        Assert.Equal("No artists to merge.", page.Intro);
        Assert.False(page.HasSuggestions);
        Assert.False(page.HasMergedSection);
        page.MergeOthersCommand.Execute(null);
        var w = Assert.IsType<MergeWizardDialog>(_shell.Modal);
        Assert.Empty(w.Ticked);
        page.MakeOneByNameCommand.Execute(null);
        Assert.Equal("", Assert.IsType<MakeOneArtistDialog>(_shell.Modal).Name);
    }

    [Fact]
    public async Task KeepApartToastsWithUndoAndKeptApartRowsUndoToo()
    {
        var rule = Guid.NewGuid();
        _api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames([], [], []));
        _api.KeepApart(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(rule);
        var page = new ArtistNamesPageViewModel(_shell);
        var s = Spelling([A("DJ Marky", 5), A("Dj Marky", 1)]);
        await new SpellingRow(s, page).KeepApartCommand.ExecuteAsync(null);
        await _api.Received(1).KeepApart(s.Id, Arg.Any<CancellationToken>());
        Assert.Equal("Kept apart: DJ Marky · Dj Marky", _shell.Toast?.Text);
        await _shell.Toast!.UndoAction!();
        await _api.Received(1).RemoveArtistNameRule(ArtistNameRuleKind.KeptApart, rule, Arg.Any<CancellationToken>());
    }

    [Fact]
    public void MergeOfOneReleaseSaysMoves()
    {
        _shell.OpenMergeDialog([A("L-Side", 1), A("L-side", 0)]);
        var d = Assert.IsType<MergeArtistsDialog>(_shell.Modal);
        Assert.Equal("1 release moves to L-Side. You can undo this in Manage artists.", d.Body);
    }

    [Fact]
    public void MakeOneArtistOfOneTrackSaysMoves()
    {
        var page = new ArtistNamesPageViewModel(_shell);
        page.MakeOne(new TogetherSuggestion("together:" + Guid.NewGuid(), "Pola & Bryson", 1, [Pola], null));
        var d = Assert.IsType<MakeOneArtistDialog>(_shell.Modal);
        Assert.Equal("1 track moves to Pola & Bryson. Pola keeps their solo tracks.", d.Body);
    }

    [Fact]
    public async Task MergeKeepsTheNameWithTheMostReleasesUnlessAnotherIsChosen()
    {
        NamedArtist main = A("L-Side", 3), b = A("L-Side", 1), c = A("L-side", 1);
        var rule = Guid.NewGuid();
        _api.MergeArtists(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(rule);
        _shell.OpenMergeDialog([c, main, b]);
        var d = Assert.IsType<MergeArtistsDialog>(_shell.Modal);

        Assert.Equal("Merge 3 artists", d.Title);
        Assert.Same(main, d.Kept.Artist);
        Assert.Equal("All 5 releases move to L-Side. You can undo this in Manage artists.", d.Body);
        d.ChooseCommand.Execute(d.Options.Single(o => o.Artist == c));
        Assert.Same(c, d.Kept.Artist);
        Assert.Contains("move to L-side.", d.Body);

        await d.ConfirmCommand.ExecuteAsync(null);
        await _api.Received(1).MergeArtists(c.Id, Arg.Is<IReadOnlyList<Guid>>(o => o.Count == 2 && o.Contains(main.Id) && o.Contains(b.Id)), Arg.Any<CancellationToken>());
        Assert.Null(_shell.Modal);
        Assert.Equal("Merged into L-side", _shell.Toast?.Text);
        Assert.True(_shell.Toast!.HasUndo);
        await _shell.Toast.UndoAction!();
        await _api.Received(1).RemoveArtistNameRule(ArtistNameRuleKind.Merge, rule, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task MakeOneArtistSaysWhatMovesAndAlsoMergesTheOtherSpelling()
    {
        _api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames([], [], []));
        var page = new ArtistNamesPageViewModel(_shell);
        var duo = Duo(PolaAnd);
        page.MakeOne(duo);
        var d = Assert.IsType<MakeOneArtistDialog>(_shell.Modal);

        Assert.Equal("Make Pola & Bryson one artist", d.Title);
        Assert.True(d.AlsoMerge);
        Assert.Equal("Also merge “Pola and Bryson”", d.AlsoMergeLabel);
        Assert.Equal("Same duo, spelled differently · 1 release", d.AlsoMergeDetail);
        Assert.Equal("84 tracks move to Pola & Bryson. Pola and Bryson keep their solo tracks.", d.Body);

        await d.ConfirmCommand.ExecuteAsync(null);
        await _api.Received(1).MakeOneArtist("Pola & Bryson", Arg.Is<IReadOnlyList<Guid>>(x => x.Single() == PolaAnd.Id), Arg.Any<CancellationToken>());
        Assert.Equal("Pola & Bryson is one artist", _shell.Toast?.Text);
        Assert.True(_shell.Toast!.HasUndo);
    }

    [Fact]
    public void MakeOneArtistByNameOpensEmptyAndNeedsAName()
    {
        var page = new ArtistNamesPageViewModel(_shell);
        page.MakeOne(null);
        var d = Assert.IsType<MakeOneArtistDialog>(_shell.Modal);
        Assert.Equal("", d.Name);
        Assert.Equal("", d.Body);
        Assert.False(d.HasOtherSpelling);
        Assert.False(d.ConfirmCommand.CanExecute(null));
        d.Name = "Bop & Subwave";
        Assert.True(d.ConfirmCommand.CanExecute(null));
        Assert.Equal("Make Bop & Subwave one artist", d.Title);
        Assert.Equal("Tracks tagged “Bop & Subwave” will show as one artist.", d.Body);
    }

    [Fact]
    public async Task ANameNoTagContainsSaysSoUnderTheFieldAndSavesNothing()
    {
        var page = new ArtistNamesPageViewModel(_shell);
        _api.MakeOneArtist(Arg.Any<string>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns<Task<Guid>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.NotFound));
        page.MakeOne(null);
        var d = (MakeOneArtistDialog)_shell.Modal!;
        d.Name = "Zed & Q";
        await d.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("No tracks have an artist tag containing “Zed & Q”.", d.Error);
        Assert.Same(d, _shell.Modal);
        Assert.Null(_shell.Toast);
        d.Name = "Zed";
        Assert.Null(d.Error);
    }

    private static MergePreviewDto Preview(string kept) => new(kept, 1, 2,
    [
        new MergePreviewReleaseDto(Guid.NewGuid(), "Iced Tea", AlbumType.Single, 2022, 1, "KAYTRANADA", true),
        new MergePreviewReleaseDto(Guid.NewGuid(), "All Along", AlbumType.EP, 2022, 3, kept, false),
    ]);

    [Fact]
    public async Task TheWizardTicksSearchesKeepsTheNameAndReviewsBeforeMerging()
    {
        NamedArtist source = A("Kaytranada", 1), other = A("KAYTRANADA", 8), duo = A("Kaytranada & Craig David", 1);
        IReadOnlyList<NamedArtist> results = [source, other, duo];
        var merged = new List<(NamedArtist Keep, IReadOnlyList<NamedArtist> Others)>();
        var w = new MergeWizardDialog(source, q => Task.FromResult(results), (k, o) => Task.FromResult(Preview(k.Name)),
            (k, o) => { merged.Add((k, o)); return Task.CompletedTask; });
        await w.Searched();

        // Step 1: the launching artist is ticked; Next needs two.
        Assert.Equal("Step 1 of 3", w.StepLabel);
        Assert.Equal("Choose artists to merge", w.Title);
        Assert.Equal(["Kaytranada"], w.Matches.Where(m => m.Selected).Select(m => m.Name));
        Assert.Equal("1 artist chosen", w.Chosen);
        Assert.False(w.NextCommand.CanExecute(null));
        w.TickCommand.Execute(w.Matches.Single(m => m.Artist == other));
        Assert.Equal("2 artists chosen", w.Chosen);
        Assert.True(w.NextCommand.CanExecute(null));
        // Ticks survive a new search.
        results = [duo];
        w.Query = "craig";
        await w.Searched();
        Assert.False(w.Matches.Single().Selected);
        Assert.Equal("2 artists chosen", w.Chosen);

        // Step 2: the most releases first, and chosen.
        await w.NextCommand.ExecuteAsync(null);
        Assert.Equal("Choose the name to keep", w.Title);
        Assert.Same(other, w.Kept);
        w.ChooseCommand.Execute(w.Options.Single(o => o.Artist == source));
        Assert.Same(source, w.Kept);

        // Step 3: the server's preview.
        await w.NextCommand.ExecuteAsync(null);
        Assert.Equal("Merge into Kaytranada", w.Title);
        Assert.Equal("1 of 2 releases will change artist.", w.Lead);
        Assert.Equal([new PreviewRow("Iced Tea", "2022 · Single · 1 track", "KAYTRANADA → Kaytranada")], w.Changing);
        Assert.Equal([new PreviewRow("All Along", "2022 · EP · 3 tracks", "")], w.Unchanged);
        Assert.Equal("No change · 1", w.UnchangedLabel);
        w.BackCommand.Execute(null);
        Assert.Equal(2, w.Step);
        await w.NextCommand.ExecuteAsync(null);
        await w.MergeCommand.ExecuteAsync(null);
        Assert.Same(source, merged.Single().Keep);
        Assert.Equal([other], merged.Single().Others);
    }

    [Fact]
    public async Task MergeWithOpensTheWizardWithThatArtistTickedAndMergingToastsWithUndo()
    {
        NamedArtist source = A("Kaytranada", 1), other = A("KAYTRANADA", 8);
        var rule = Guid.NewGuid();
        ArtistListItemDto Dto(NamedArtist a) => new() { Id = a.Id, Name = a.Name, ReleaseCount = a.ReleaseCount, Favorited = false };
        _api.SearchArtists(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([Dto(source), Dto(other)]);
        _api.MergePreview(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(Preview("KAYTRANADA"));
        _api.MergeArtists(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(rule);
        await _shell.MergeWith(new ArtistTarget(source.Id, source.Name));
        var w = Assert.IsType<MergeWizardDialog>(_shell.Modal);
        await w.Searched();
        Assert.Equal([source.Id], w.Ticked.Select(t => t.Id));
        w.TickCommand.Execute(w.Matches.Single(m => m.Artist.Id == other.Id));
        await w.NextCommand.ExecuteAsync(null);
        await w.NextCommand.ExecuteAsync(null);
        await w.MergeCommand.ExecuteAsync(null);
        await _api.Received(1).MergeArtists(other.Id, Arg.Is<IReadOnlyList<Guid>>(o => o.Single() == source.Id), Arg.Any<CancellationToken>());
        Assert.Null(_shell.Modal);
        Assert.Equal("Merged into KAYTRANADA", _shell.Toast?.Text);
        await _shell.Toast!.UndoAction!();
        await _api.Received(1).RemoveArtistNameRule(ArtistNameRuleKind.Merge, rule, Arg.Any<CancellationToken>());
    }

    /// <summary>Review of 106: merged but the reload after it fails: still the toast with Undo, no "Couldn't merge" error.</summary>
    [Fact]
    public async Task AFailedReloadAfterMergingStillToastsWithUndo()
    {
        NamedArtist a = A("Kaytranada", 1), b = A("KAYTRANADA", 8);
        var rule = Guid.NewGuid();
        ArtistListItemDto Dto(NamedArtist x) => new() { Id = x.Id, Name = x.Name, ReleaseCount = x.ReleaseCount, Favorited = false };
        _api.SearchArtists(Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns([Dto(a), Dto(b)]);
        _api.MergePreview(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(Preview("KAYTRANADA"));
        _api.MergeArtists(Arg.Any<Guid>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>()).Returns(rule);
        _shell.OpenMergeWizard(null, () => throw new InvalidOperationException("reload broke"));
        var w = Assert.IsType<MergeWizardDialog>(_shell.Modal);
        w.Query = "kay";
        await w.Searched();
        foreach (var m in w.Matches.ToList()) w.TickCommand.Execute(m);
        await w.NextCommand.ExecuteAsync(null);
        await w.NextCommand.ExecuteAsync(null);
        await w.MergeCommand.ExecuteAsync(null);
        Assert.Null(w.Error);
        Assert.Null(_shell.Modal);
        Assert.Equal("Merged into KAYTRANADA", _shell.Toast?.Text);
        Assert.NotNull(_shell.Toast?.UndoAction);
    }

    /// <summary>After a merge the open artist page loads again; a page for an artist merged away opens the kept one.</summary>
    [Fact]
    public async Task MergingRefreshesTheOpenArtistPage()
    {
        NamedArtist kept = A("KAYTRANADA", 8), gone = A("Kaytranada", 1);
        _api.Artist(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(c => new ArtistDto
        {
            Id = c.Arg<Guid>(), Name = "x", Favorited = false, Releases = [], FeaturedIn = [], RemixerIn = [], InCompilation = [],
        });
        _api.MostPlayedArtistTracks(Arg.Any<Guid>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns<Task<PlayedTrackDtoPaginatedQuery>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.NotFound));

        _shell.OpenArtist(kept.Id, kept.Name);
        await _shell.CurrentPage!.EnsureLoaded();
        await _shell.ArtistsChanged(kept, [gone]);
        await _api.Received(2).Artist(kept.Id, Arg.Any<CancellationToken>());

        _shell.OpenArtist(gone.Id, gone.Name);
        await _shell.CurrentPage!.EnsureLoaded();
        await _shell.ArtistsChanged(kept, [gone]);
        Assert.Equal(kept.Id, Assert.IsType<ArtistPageViewModel>(_shell.CurrentPage).Id);
    }

    /// <summary>8 s with Undo, 4 without.</summary>
    [Fact]
    public void AToastWithUndoLastsEightSecondsOthersFour()
    {
        Assert.Equal(TimeSpan.FromSeconds(4), ShellViewModel.Lifetime(new ToastViewModel(null, "Merged into X", () => Task.CompletedTask)));
        Assert.Equal(TimeSpan.FromSeconds(2.5), ShellViewModel.Lifetime(new ToastViewModel(null, "Saved", null)));
        Assert.Equal(TimeSpan.FromSeconds(4), ShellViewModel.Lifetime(new ToastViewModel(null, "Two", null) { Detail = "lines" }));
    }

    /// <summary>Held (hover or focus), it stays; let go, its time starts again.</summary>
    [Fact]
    public void AHeldToastStaysAndItsTimeStartsAgainWhenLetGo()
    {
        _shell.ShowToast(new ToastViewModel(null, "Saved", null));
        _shell.HoverToast(true);
        _time.Advance(TimeSpan.FromSeconds(4.3));
        Assert.NotNull(_shell.Toast);
        _shell.HoverToast(false);
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.NotNull(_shell.Toast);
        _time.Advance(TimeSpan.FromSeconds(2.5));
        Assert.Null(_shell.Toast);
    }

    [Fact]
    public void MergeWithIsTheLastArtistMenuItemForAdminsOnly()
    {
        var target = new ArtistTarget(Guid.NewGuid(), "X");
        Assert.DoesNotContain(_shell.ArtistMenu(target), e => e.Label == "Merge with…");
        _shell.IsAdmin = true;
        var menu = _shell.ArtistMenu(target);
        Assert.Equal("Merge with…", menu[^1].Label);
        Assert.True(menu[^2].IsSeparator);
    }
}
