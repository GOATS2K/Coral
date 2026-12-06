using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>W19 artist merge and never-split names (README "Round W19", edbe9fa).</summary>
public class ArtistNamesTests
{
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();

    public ArtistNamesTests()
    {
        var player = new Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(player, new SessionStore(Path.Combine(TestTemp.Root, "coral-names-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    private static NamedArtist A(string name, int releases) => new(Guid.NewGuid(), name, releases);
    private static SpellingSuggestion Spelling(IReadOnlyList<NamedArtist> artists) => new("spelling:" + Guid.NewGuid(), artists, artists.Sum(a => a.ReleaseCount));

    private static readonly NamedArtist Pola = A("Pola", 6), Bryson = A("Bryson", 4), PolaAnd = A("Pola and Bryson", 1);

    private static TogetherSuggestion Duo(NamedArtist? other = null) => new("together:" + Guid.NewGuid(), "Pola & Bryson", 84, [Pola, Bryson], other);

    [Fact]
    public async Task ThePageListsSuggestionsAndWhatsDoneNewestFirst()
    {
        _api.ArtistNames(Arg.Any<CancellationToken>()).Returns(new ArtistNames(
            [Spelling([A("L-side", 1), A("L-Side", 3), A("L-Side ", 1)])],
            [Duo(PolaAnd), new TogetherSuggestion("together:" + Guid.NewGuid(), "Madlib & Freddie Gibbs", 32, [], null)],
            [
                new ArtistNameRule(Guid.NewGuid(), ArtistNameRuleKind.NeverSplit, "Chase & Status", [], new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero)),
                new ArtistNameRule(Guid.NewGuid(), ArtistNameRuleKind.Merge, "DJ Marky", ["Dj Marky"], new DateTimeOffset(2026, 12, 5, 12, 0, 0, TimeSpan.Zero)),
            ]));
        var page = new ArtistNamesPageViewModel(_shell);
        await page.EnsureLoaded();

        Assert.Equal("Same name, different spelling · 1", page.SpellingsHeader);
        Assert.Equal("L-Side · L-side · L-Side ", page.Spellings[0].Names);
        Assert.Equal("3 names · 5 releases", page.Spellings[0].Detail);
        Assert.Equal("Often credited together · 2", page.TogetherHeader);
        Assert.Equal("Credited together on 84 tracks · Also tagged Pola and Bryson", page.Together[0].Detail);
        Assert.Equal("Credited together on 32 tracks", page.Together[1].Detail);
        Assert.Equal(["DJ Marky", "Chase & Status"], page.Done.Select(d => d.Name));
        Assert.Equal("Merged · Also: Dj Marky · 5 Dec", page.Done[0].Detail);
        Assert.Equal("Unmerge", page.Done[0].Action);
        Assert.Equal("One artist, never split · 4 Dec", page.Done[1].Detail);
        Assert.Equal("Split again", page.Done[1].Action);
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
        Assert.Equal("All 5 releases will be under L-Side. Your music files aren’t changed, and you can unmerge in Settings.", d.Body);
        d.ChooseCommand.Execute(d.Options.Single(o => o.Artist == c));
        Assert.Same(c, d.Kept.Artist);
        Assert.Contains("under L-side.", d.Body);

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
        Assert.Equal("84 tracks move to Pola & Bryson, and tags reading “Pola & Bryson” stay one artist on every rescan. "
            + "Pola and Bryson keep their solo tracks. Your music files aren’t changed.", d.Body);

        await d.ConfirmCommand.ExecuteAsync(null);
        await _api.Received(1).MakeOneArtist("Pola & Bryson", Arg.Is<IReadOnlyList<Guid>>(x => x.Single() == PolaAnd.Id), Arg.Any<CancellationToken>());
        Assert.Equal("Pola & Bryson is one artist", _shell.Toast?.Text);
        Assert.True(_shell.Toast!.HasUndo);
    }

    [Fact]
    public void AddANameOpensTheDialogEmptyAndNeedsAName()
    {
        var page = new ArtistNamesPageViewModel(_shell);
        page.AddNameCommand.Execute(null);
        var d = Assert.IsType<MakeOneArtistDialog>(_shell.Modal);
        Assert.Equal("", d.Name);
        Assert.False(d.HasOtherSpelling);
        Assert.False(d.ConfirmCommand.CanExecute(null));
        d.Name = "Bop & Subwave";
        Assert.True(d.ConfirmCommand.CanExecute(null));
        Assert.Equal("Make Bop & Subwave one artist", d.Title);
    }

    [Fact]
    public async Task ANameNoTagContainsSaysSoUnderTheFieldAndSavesNothing()
    {
        var page = new ArtistNamesPageViewModel(_shell);
        _api.MakeOneArtist(Arg.Any<string>(), Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<CancellationToken>())
            .Returns<Task<Guid>>(_ => throw new CoralApiException(new ApiError { Error = "none" }, System.Net.HttpStatusCode.NotFound));
        page.AddNameCommand.Execute(null);
        var d = (MakeOneArtistDialog)_shell.Modal!;
        d.Name = "Zed & Q";
        await d.ConfirmCommand.ExecuteAsync(null);
        Assert.Equal("No tracks have an artist tag containing “Zed & Q”.", d.Error);
        Assert.Same(d, _shell.Modal);
        Assert.Null(_shell.Toast);
        d.Name = "Zed";
        Assert.Null(d.Error);
    }

    [Fact]
    public async Task ThePickerShowsTheServersMatchesWithoutTheArtistItselfAndNextOpensTheMergeDialog()
    {
        NamedArtist source = A("Kaytranada", 1), other = A("KAYTRANADA", 8), duo = A("Kaytranada & Craig David", 1);
        var queries = new List<string>();
        _shell.Modal = new MergePickerDialog(source, q =>
        {
            queries.Add(q);
            return Task.FromResult<IReadOnlyList<NamedArtist>>([source, other, duo]);
        }, (s, o) => _shell.OpenMergeDialog([s, o]));
        var picker = (MergePickerDialog)_shell.Modal;
        Assert.Equal("Merge Kaytranada with…", picker.Title);
        Assert.False(picker.NextCommand.CanExecute(null));
        picker.Query = "kay";
        await picker.Searched();
        Assert.Equal(["KAYTRANADA", "Kaytranada & Craig David"], picker.Matches.Select(m => m.Name));
        Assert.Contains("kay", queries);
        // Nothing preselected: Next waits for a pick (Web design, 2026-12-06), and the pick survives more typing.
        Assert.DoesNotContain(picker.Matches, m => m.Selected);
        Assert.False(picker.NextCommand.CanExecute(null));
        picker.ChooseCommand.Execute(picker.Matches[0]);
        Assert.True(picker.NextCommand.CanExecute(null));
        picker.Query = "kayt";
        await picker.Searched();
        Assert.True(picker.Matches.Single(m => m.Selected).Artist == other);
        picker.NextCommand.Execute(null);
        var merge = Assert.IsType<MergeArtistsDialog>(_shell.Modal);
        Assert.Equal("Merge 2 artists", merge.Title);
        Assert.Same(other, merge.Kept.Artist);
    }

    [Fact]
    public async Task TypingQuicklyShowsOnlyTheNewestQuerysResultsOnce()
    {
        var source = A("Kaytranada", 1);
        var slow = new TaskCompletionSource<IReadOnlyList<NamedArtist>>();
        var newest = A("KAYTRANADA", 8);
        var picker = new MergePickerDialog(source, q => q == "k" ? slow.Task : Task.FromResult<IReadOnlyList<NamedArtist>>([newest, newest]), (_, _) => { });
        picker.Query = "k";
        await Task.Delay(200); // the first search is waiting on the server
        picker.Query = "kay";
        await picker.Searched();
        slow.SetResult([A("Kano", 3)]); // the older answer arrives last
        await Task.Delay(50);
        Assert.Equal(["KAYTRANADA"], picker.Matches.Select(m => m.Name));
    }

    [Fact]
    public void MergeWithIsTheLastArtistMenuItemForAdminsOnly()
    {
        var target = new ArtistTarget(Guid.NewGuid(), "X");
        Assert.DoesNotContain(_shell.ArtistMenu(target), e => e.Label == "Merge with…");
        _shell.IsAdmin = true;
        var menu = _shell.ArtistMenu(target);
        Assert.Equal("Merge with…", menu[^1].Label);
        Assert.Equal("Discography", menu[^2].Label);
    }
}
