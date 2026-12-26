using Coral.Database;
using Coral.Database.Models;
using Coral.Dto.Models;
using Coral.Inference;
using Coral.Services.Helpers;
using Coral.Services.Mixes;
using Coral.TestProviders;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Coral.Services.Tests;

/// <summary>Tracklists as users make, edit and lose them. "The mix" is Believe, made an hour long.</summary>
public class MixServiceTests(DatabaseFixture fixture) : TransactionTestBase(fixture)
{
    private const int Hour = 3600;
    private readonly IMixEvents _events = Substitute.For<IMixEvents>();
    private readonly IEmbeddingService _store = Substitute.For<IEmbeddingService>();
    private readonly MixQueue _queue = new();
    private readonly FakeTimeProvider _time = new();
    private bool _storeClosed;
    private bool _learned = true;
    private LibraryLearning? _learning;

    private CoralDbContext Db => TestDatabase.Context;
    private Guid Mix => TestDatabase.Believe.Id;
    private Track Tune => TestDatabase.LilSouljah;
    private Track Other => TestDatabase.Zusterliefde;

    private LibraryLearning Learning => _learning ??= new LibraryLearning(_store,
        new ServiceCollection().AddSingleton(Db).BuildServiceProvider().GetRequiredService<IServiceScopeFactory>(), _time) { StoreClosed = () => _storeClosed };

    private MixService Mixes() => new(Db, Learning, _queue, _events, new AlbumMappingHelper(Db), new FavoritedMappingHelper(Db));
    private MixSearches Searches() => new(Db, Learning, NullLogger<MixSearches>.Instance);

    private async Task Start()
    {
        TestDatabase.SignIn();
        TestDatabase.Believe.DurationInSeconds = Hour;
        TestDatabase.Believe.AudioFile.FilePath = "/music/mixes/night-ferry.mp3";
        TestDatabase.Believe.AudioFile.FileSizeInBytes = 1000;
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        _store.GetFingerprintedTrackIdsAsync(Chroma.Version)
            .Returns(async _ => _learned ? (await Db.Tracks.Select(t => t.Id).ToListAsync()).ToHashSet() : []);
    }

    private static TuneInfo Info(Track t) => new(t.Id, "x", t.Title);
    private FoundTune[] Found => [new(0, 600, Info(Tune), false, [Tune.Id]), new(600, 1200, null, false, []), new(1200, Hour, Info(Other), true, [Other.Id, Tune.Id])];

    /// <summary>The mix with <see cref="Found"/> as its tracklist.</summary>
    private async Task<MixDto> Searched()
    {
        await Start();
        await Mixes().Make([Mix]);
        await Searches().SaveAsync((await Searches().NextAsync(default))!, Found);
        return await Get();
    }

    private async Task<MixDto> Get()
    {
        Db.ChangeTracker.Clear();
        return (await Mixes().Get(Mix))!;
    }

    private static MixTuneUpdateDto Sent(MixTuneDto t) => new()
    {
        Id = t.Id, Start = t.Start, TrackId = t.Track?.Id, Artist = t.Artist, Title = t.Title, Maybe = t.Maybe, Over = t.Over, ByUser = t.ByUser,
        Matches = t.Matches.Select(m => m.Id).ToList(),
    };

    private async Task<MixOutcome> Save(MixDto mix, IEnumerable<MixTuneUpdateDto> tunes, bool undo = false, bool edited = false)
    {
        Db.ChangeTracker.Clear();
        return await Mixes().Save(Mix, new MixTunesUpdateDto { Revision = mix.Revision, Tunes = tunes.ToList(), Undo = undo, Edited = edited });
    }

    private static string Lines(MixDto mix) => string.Join("; ", mix.Tunes.Select(t => $"{t.Start} {t.Title ?? "ID"}{(t.Maybe ? "?" : "")}{(t.ByUser ? "!" : "")}"));

    [Fact]
    public async Task ASearch_MakesTheTracklist()
    {
        var mix = await Searched();
        Assert.Equal(MixState.Ready, mix.State);
        Assert.Equal($"0 {Tune.Title}; 600 ID; 1200 {Other.Title}?", Lines(mix));
        Assert.Equal([600, 1200, Hour], mix.Tunes.Select(t => t.End));
        Assert.Equal([Other.Id, Tune.Id], mix.Tunes[2].Matches.Select(m => m.Id));
        Assert.False(mix.Edited);
        Assert.Equal([(Mix, 0, 600), (Mix, 1200, Hour)],
            (await Mixes().MixesWith(Tune.Id)).Concat(await Mixes().MixesWith(Other.Id)).Select(a => (a.Mix.Id, a.Start, a.End)));
    }

    [Fact]
    public async Task LongTracks_AreOffered_UntilTheUserDecides_ButNotSpokenWord()
    {
        await Start();
        Assert.Equal([Mix], (await Mixes().List()).Suggested);

        Assert.Equal(MixOutcome.Done, await Mixes().Hide(Mix));
        var hidden = await Mixes().List();
        Assert.Empty(hidden.Suggested);
        Assert.Empty(hidden.Mixes);
        Assert.Null(await Mixes().Get(Mix));
        Assert.Equal(MixState.NotAMix, (await Db.MixTracklists.AsNoTracking().SingleAsync()).State);

        await Speech(Tune.Id, Hour);
        Assert.Empty((await Mixes().List()).Suggested);
        await Mixes().OfferAgain(Mix);
        Assert.Equal([Mix], (await Mixes().List()).Suggested);
    }

    private async Task Speech(Guid trackId, int seconds)
    {
        await Lasts(trackId, seconds);
        Db.Tracks.Include(t => t.Genres).First(t => t.Id == trackId).Genres.Add(new Genre { Name = "Hörbuch" });
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
    }

    private Task Lasts(Guid trackId, int seconds) =>
        Db.Tracks.Where(t => t.Id == trackId).ExecuteUpdateAsync(s => s.SetProperty(t => t.DurationInSeconds, seconds));

    private async Task<MixMarkedDto> Mark(bool isMix, params Guid[] trackIds)
    {
        Db.ChangeTracker.Clear();
        var answer = await Mixes().Mark(trackIds, isMix);
        Assert.Equal(MixOutcome.Done, answer.Outcome);
        return answer.Marked!;
    }

    private async Task<HashSet<Guid>> InMixes()
    {
        var page = await Mixes().Page(0, 600);
        var ids = page.Tracks.Select(t => t.Id).ToHashSet();
        Assert.Equal(ids.Count, page.Total);
        Assert.Equal(ids, (await Mixes().List()).InMixes.ToHashSet());
        return ids;
    }

    private Task<List<MixTracklist>> Rows() => Db.MixTracklists.AsNoTracking().Include(m => m.Tunes).ToListAsync();

    [Fact]
    public async Task ThePage_HasTheLongTracks_LongestFirst_WithArtwork()
    {
        await Start();
        await Lasts(Tune.Id, 30 * 60);
        await Lasts(Other.Id, 30 * 60 - 1);
        await Lasts(TestDatabase.Yasukuni.Id, 2 * Hour);
        await Speech(TestDatabase.Combo.Id, 3 * Hour);
        Db.Artworks.Add(new Artwork { AlbumId = TestDatabase.Believe.AlbumId, Colors = [] });
        await Db.SaveChangesAsync();

        var first = await Mixes().Page(0, 2);
        Assert.Equal(3, first.Total);
        Assert.Equal([TestDatabase.Yasukuni.Id, Mix], first.Tracks.Select(t => t.Id));
        Assert.NotNull(first.Tracks[1].Album.Artworks);
        var second = await Mixes().Page(2, 2);
        Assert.Equal(3, second.Total);
        Assert.Equal([Tune.Id], second.Tracks.Select(t => t.Id));
    }

    public static TheoryData<MixState> States => new(Enum.GetValues<MixState>());

    [Theory]
    [MemberData(nameof(States))]
    public async Task EveryStateButNo_IsInMixes_AndOnlyAMarkIsOffered(MixState state)
    {
        await Start();
        await Lasts(Mix, 20 * 60);
        Assert.Empty(await InMixes());
        Db.MixTracklists.Add(new MixTracklist { TrackId = Mix, State = state });
        await Db.SaveChangesAsync();
        Assert.Equal(state != MixState.NotAMix, (await InMixes()).Contains(Mix));
        var list = await Mixes().List();
        Assert.Equal(state == MixState.Marked, list.Suggested.Contains(Mix));
        Assert.Equal(state is not (MixState.NotAMix or MixState.Removed or MixState.Marked), list.Mixes.Count == 1);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ATrackTakenOut_KeepsItsTracklist_ThroughARescan(bool moved)
    {
        var mix = await Searched();
        await Save(mix, mix.Tunes.Select(Sent).Take(1));
        Assert.Equal([Mix], (await Mark(false, Mix)).Changed);
        Assert.Null(await Mixes().Get(Mix));

        var id = moved ? await Move("/music/other/night-ferry.mp3") : Mix;
        await Files().FollowAsync();
        Assert.Empty(await InMixes());

        Assert.Equal([id], (await Mark(true, id)).Changed);
        Assert.Equal($"0 {Tune.Title}", await After(id));
    }

    [Theory]
    [InlineData(false, Hour, false)]
    [InlineData(false, Hour, true)]
    [InlineData(true, 20 * 60, false)]
    [InlineData(true, 20 * 60, true)]
    public async Task AMarkWithoutATracklist_StaysThroughARescan(bool isMix, int seconds, bool moved)
    {
        await Start();
        await Lasts(Mix, seconds);
        Assert.Equal([Mix], (await Mark(isMix, Mix)).Changed);
        var id = moved ? await Move("/music/other/night-ferry.mp3") : Mix;
        await Lasts(id, seconds);
        await Files().FollowAsync();
        Assert.Equal(id, (await Rows()).Single().TrackId);
        Assert.Equal(isMix, (await InMixes()).Contains(id));
    }

    [Fact]
    public async Task Yes_OnATrackAlreadyInMixes_HoldsWhenItBecomesSpeech()
    {
        await Start();
        Assert.Empty((await Mark(true, Mix)).Changed);
        await Speech(Mix, Hour);
        Assert.Equal([Mix], await InMixes());
    }

    [Theory]
    [InlineData(MixState.Waiting)]
    [InlineData(MixState.Removed)]
    public async Task Yes_LeavesOtherStatesAsTheyAre(MixState state)
    {
        await Searched();
        await Db.MixTracklists.ExecuteUpdateAsync(s => s.SetProperty(m => m.State, state));
        await Lasts(Tune.Id, Hour);
        await Mark(false, Tune.Id);

        Assert.Equal([Tune.Id], (await Mark(true, Mix, Tune.Id)).Changed);
        await Mixes().OfferAgain(Mix);

        var row = (await Rows()).Single(m => m.TrackId == Mix);
        Assert.Equal((state, 3), (row.State, row.Tunes.Count));
        Assert.Equal(state == MixState.Waiting, (await Searches().NextAsync(default))?.TrackId == Mix);
    }

    [Fact]
    public async Task No_OnAShortTrack_DoesNothing()
    {
        await Start();
        Assert.Empty((await Mark(false, Tune.Id)).Changed);
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task SeveralAtOnce_SayWhatChanged_AndWhatTheAlbumStillHas()
    {
        await Start();
        var album = new[] { Tune.Id, Other.Id, TestDatabase.Starlight.Id };
        foreach (var id in album) await Lasts(id, Hour);
        Assert.Empty((await Mark(false, Mix)).More);

        var answer = await Mark(false, Mix, Tune.Id);
        Assert.Equal([Tune.Id], answer.Changed);
        Assert.Equal(album.Skip(1).ToHashSet(), answer.More.ToHashSet());

        var undone = await Mark(true, [.. answer.Changed]);
        Assert.Equal([Tune.Id], undone.Changed);
        Assert.Empty(undone.More);
        Assert.Equal(album.ToHashSet(), await InMixes());
    }

    [Fact]
    public async Task OneTrackThatCantBeMarked_ChangesNone()
    {
        await Start();
        Assert.Equal(MixOutcome.TrackNotFound, (await Mixes().Mark([Mix, Guid.NewGuid()], false)).Outcome);
        Assert.Equal(MixOutcome.TooShort, (await Mixes().Mark([Mix, Tune.Id], true)).Outcome);
        await Db.SaveChangesAsync();
        Assert.Empty(await Rows());
    }

    [Fact]
    public async Task AnotherDeviceMarksATrackDuringTheSave_ItIsNotInChanged()
    {
        await Start();
        await Lasts(Tune.Id, Hour);
        var mixes = new MixService(Interrupted(async _ => await Mark(false, Tune.Id)), Learning, _queue, _events,
            new AlbumMappingHelper(Db), new FavoritedMappingHelper(Db));
        var answer = await mixes.Mark([Mix, Tune.Id], false);
        Assert.Equal([Mix], answer.Marked!.Changed);
        Assert.Empty(await InMixes());
    }

    [Fact]
    public async Task No_WhileASearchSaves_StaysNo_WithTheLinesFromBefore()
    {
        var mix = await Searched();
        await Save(mix, mix.Tunes.Select(Sent).Take(1));
        await Mixes().FindAgain(Mix);
        var search = (await Searches().NextAsync(default))!;
        await InterruptedBy(async _ => await Mark(false, Mix)).SaveAsync(search, Found);
        Assert.Empty(await InMixes());

        // Undo of a hidden offer keeps them too
        await Mixes().OfferAgain(Mix);
        Assert.Equal($"0 {Tune.Title}", await After(Mix));
    }

    [Fact]
    public async Task ATracklistForAMarkedTrack_StartsASearch()
    {
        await Start();
        await Mark(true, Mix);
        Assert.Null(await Mixes().Get(Mix));
        await Mixes().Make([Mix]);
        Assert.Equal(MixState.Waiting, (await Get()).State);
    }

    [Theory]
    [InlineData("Audio Book", true)]
    [InlineData("Hörbuch", true)]
    [InlineData("HÖRSPIEL (Krimi)", true)]
    [InlineData("Podcasts", true)]
    [InlineData("Livre audio", true)]
    [InlineData("Théâtre radiophonique", true)]
    [InlineData("Audiolibros", true)]
    [InlineData("Ljudböcker", true)]
    [InlineData("Föredrag", true)]
    [InlineData("Drum & Bass", false)]
    [InlineData("Digital Hardcore", false)] // "tal" is Swedish for speech
    [InlineData("Contemporary R&B", false)]
    public void SpokenWord_IsKnownInFiveLanguages(string genre, bool spoken) => Assert.Equal(spoken, SpokenWord.Is(genre));

    [Fact]
    public async Task Make_TakesOnlyLongTracks()
    {
        await Start();
        Assert.Equal(MixOutcome.TooShort, await Mixes().Make([Tune.Id]));
        Assert.Equal(MixOutcome.TrackNotFound, await Mixes().Make([Guid.NewGuid()]));
        Assert.Empty(await Db.MixTracklists.ToListAsync());
    }

    [Fact]
    public async Task WithoutAllFingerprints_TheMixLearns_AndTellsHowFar()
    {
        _learned = false;
        await Start();
        await Mixes().Make([Mix]);
        var total = await Db.Tracks.CountAsync(t => t.DurationInSeconds >= 60 && t.DurationInSeconds <= 900);
        Learning.GiveUp(Tune.Id); // its file can't be read: done

        var mix = await Get();
        Assert.Equal(MixState.Learning, mix.State);
        Assert.Equal(new MixLearningDto { Done = 1, Total = total }, mix.Learning);
        // 11 tracks in 200 s: the rest at 20 s each
        for (var i = 0; i < 11; i++, _time.Advance(TimeSpan.FromSeconds(20))) Learning.Speed.Finished();
        Assert.Equal((total - 1) * 20, (await Get()).Learning!.SecondsLeft);
        Assert.True((await Searches().ReleaseAsync(new HashSet<Guid>(), default)).StillWaiting);
        Assert.Null(await Searches().NextAsync(default));

        _learned = true;
        Assert.Equal([Mix], (await Searches().ReleaseAsync(new HashSet<Guid>(), default)).Released);
        Assert.NotNull(await Searches().NextAsync(default));
    }

    [Fact]
    public async Task WithTheStoreClosed_ThePageSaysWhy()
    {
        _storeClosed = true;
        await Start();
        Assert.Equal(MixOutcome.Done, await Mixes().Make([Mix]));
        Assert.Equal("Coral can’t look for tracks right now. Check the server log.", (await Get()).Problem);
        Assert.Null(await Searches().NextAsync(default));
    }

    [Fact]
    public async Task AnEdit_IsTheUsers_AndAnOldRevisionIsRefused()
    {
        var mix = await Searched();
        var tunes = mix.Tunes.Select(Sent).ToList();
        tunes[2] = tunes[2] with { Maybe = false }; // "This is right"
        Assert.Equal(MixOutcome.Done, await Save(mix, tunes));

        var after = await Get();
        Assert.Equal($"0 {Tune.Title}; 600 ID; 1200 {Other.Title}!", Lines(after));
        Assert.Equal(2, after.Tunes[2].Matches.Count);
        Assert.True(after.Edited);
        Assert.Equal(MixOutcome.Changed, await Save(mix, tunes));
        Assert.Equal(MixOutcome.BadTime, await Save(after, [tunes[0] with { Start = Hour + 1 }]));
    }

    [Fact]
    public async Task Undo_BringsTheLineBackAsItWas()
    {
        var mix = await Searched();
        var tunes = mix.Tunes.Select(Sent).ToList();
        await Save(mix, [tunes[0] with { TrackId = null, Artist = "Mira Holt", Title = "Two Rivers", Matches = [] }, tunes[1]]);
        var edited = await Get();
        Assert.Equal("0 Two Rivers!; 600 ID", Lines(edited));

        Assert.Equal(MixOutcome.Done, await Save(edited, tunes, undo: true, edited: false));
        var back = await Get();
        Assert.Equal(Lines(mix), Lines(back));
        Assert.Equal(mix.Tunes.Select(t => t.Matches.Count), back.Tunes.Select(t => t.Matches.Count));
        Assert.False(back.Edited);
    }

    [Fact]
    public async Task ChangeToIdId_StaysTheUsers_AndANewLineWithNoNameIsFree()
    {
        var mix = await Searched();
        var tunes = mix.Tunes.Select(Sent).ToList();
        tunes[0] = tunes[0] with { TrackId = null, Artist = null, Title = null };
        tunes.Insert(1, new MixTuneUpdateDto { Start = 300 });
        await Save(mix, tunes);
        Assert.Equal($"0 ID!; 300 ID; 600 ID; 1200 {Other.Title}?", Lines(await Get()));
    }

    [Fact]
    public async Task ATrackThatIsGone_LeavesItsName_AndAMatchThatIsGoneGoes()
    {
        var mix = await Searched();
        await Db.Tracks.Where(t => t.Id == Tune.Id).ExecuteDeleteAsync();
        // The app still sends the ids it knew
        Assert.Equal(MixOutcome.Done, await Save(mix, mix.Tunes.Select(Sent)));

        var after = await Get();
        Assert.Equal((null, Tune.Title, false), (after.Tunes[0].Track, after.Tunes[0].Title, after.Tunes[0].ByUser));
        Assert.Equal([Other.Id], after.Tunes[2].Matches.Select(m => m.Id));
    }

    [Fact]
    public async Task FindAgain_BetweenTheUsersLines_NamesOnlyFreeLines()
    {
        var mix = await Searched();
        var tunes = mix.Tunes.Select(Sent).ToList();
        tunes[2] = tunes[2] with { Start = 1300, Maybe = false };
        await Save(mix, [tunes[0] with { TrackId = null, Artist = null, Title = null }, tunes[1], tunes[2]]);

        await Mixes().FindAgain(Mix);
        var search = (await Searches().NextAsync(default))!;
        // It would also name the user's ID - ID, move the last tune, and add one
        await Searches().SaveAsync(search,
            [new(0, 600, Info(Tune), false, [Tune.Id]), new(620, 1250, Info(TestDatabase.GimmeASec), true, [TestDatabase.GimmeASec.Id]), new(1250, Hour, Info(Tune), false, [])]);

        var after = await Get();
        Assert.Equal($"0 ID!; 600 {TestDatabase.GimmeASec.Title}?; 1300 {Other.Title}!", Lines(after));
        Assert.Equal(2, after.Tunes[2].Matches.Count);
    }

    /// <summary>The mix after the user set these lines: "Maybe" is off where it was on, and on where it was off.</summary>
    private async Task<MixDto> Confirmed(params int[] lines)
    {
        var mix = await Searched();
        await Save(mix, mix.Tunes.Select(Sent).Select((t, i) => lines.Contains(i) ? t with { Maybe = !t.Maybe } : t));
        return await Get();
    }

    private async Task<string> FoundAgain(params FoundTune[] found)
    {
        await Mixes().FindAgain(Mix);
        await Searches().SaveAsync((await Searches().NextAsync(default))!, found);
        return Lines(await Get());
    }

    [Fact]
    public async Task FindAgain_AfterThisIsRight_MakesTheOtherLinesAnew()
    {
        // The last line, a Maybe, is right. Coral hears its tune earlier now: the user's start stays
        await Confirmed(2);
        var third = TestDatabase.GimmeASec;
        Assert.Equal($"0 {Tune.Title}; 700 {third.Title}; 1200 {Other.Title}!", await FoundAgain(
            new(0, 700, Info(Tune), false, []), new(700, 1100, Info(third), false, []), new(1100, Hour, Info(Other), false, [])));
    }

    [Fact]
    public async Task FindAgain_AfterTheUsersLine_ItsTuneRunsOn_AndAShortRestIsNoLine()
    {
        await Confirmed(0);
        var third = TestDatabase.GimmeASec;
        // The user's tune until 800; then the next one from there
        Assert.Equal($"0 {Tune.Title}?!; 800 {third.Title}", await FoundAgain(
            new(0, 800, Info(Tune), false, []), new(800, Hour, Info(third), false, [])));
        // Another tune only 20 s into the stretch that starts at 800
        Assert.Equal($"0 {Tune.Title}?!; 820 {third.Title}", await FoundAgain(
            new(0, 820, Info(Other), false, []), new(820, Hour, Info(third), false, [])));
    }

    [Fact]
    public async Task FindAgain_NeverPutsANeighboursTitleOnAFreeLine_OrATuneThatFillsLessThanHalf()
    {
        var mix = await Confirmed(0, 2);
        await Mixes().FindAgain(Mix);
        await Searches().SaveAsync((await Searches().NextAsync(default))!,
            [new(0, 1000, Info(Tune), false, []), new(1000, 1200, Info(TestDatabase.GimmeASec), false, []), new(1200, Hour, null, false, [])]);
        Assert.Equal(Lines(mix), Lines(await Get()));
    }

    [Fact]
    public async Task FindAgain_GivesAFreeLineTheTracksItCanBe()
    {
        var mix = await Confirmed(0, 2);
        await Mixes().FindAgain(Mix);
        await Searches().SaveAsync((await Searches().NextAsync(default))!, [new(0, 600, null, false, []), new(600, 1200, null, false, [Tune.Id, Other.Id])]);
        var after = await Get();
        Assert.Equal(Lines(mix), Lines(after));
        Assert.Equal([Tune.Id, Other.Id], after.Tunes[1].Matches.Select(m => m.Id));
    }

    [Fact]
    public async Task UndoAfterAnotherChange_ChangesNothing()
    {
        var mix = await Searched();
        await Save(mix, mix.Tunes.Select(Sent).Skip(1));
        var edited = await Get();
        await Save(edited, edited.Tunes.Select(Sent).Take(1));
        Assert.Equal(MixOutcome.Changed, await Save(edited, mix.Tunes.Select(Sent), undo: true));
        Assert.Equal("600 ID", Lines(await Get()));
    }

    [Fact]
    public async Task AnImportDuringTheSearch_Stays()
    {
        await Start();
        await Mixes().Make([Mix]);
        var search = (await Searches().NextAsync(default))!;
        await Save(await Get(), [new() { Start = 0, Artist = "Mira Holt", Title = "Two Rivers" }, new() { Start = 1150 }]);

        await Searches().SaveAsync(search, Found);

        Assert.Equal($"0 Two Rivers!; 1150 {Other.Title}?", Lines(await Get()));
        Assert.Equal(MixState.Ready, (await Get()).State);
    }

    /// <summary>The first save meets a change made after it read the list.</summary>
    private MixSearches InterruptedBy(Func<CoralDbContext, Task> change) => new(Interrupted(change), Learning, NullLogger<MixSearches>.Instance);

    private CoralDbContext Interrupted(Func<CoralDbContext, Task> change)
    {
        var options = new DbContextOptionsBuilder<CoralDbContext>().UseSqlite(Db.Database.GetDbConnection())
            .AddInterceptors(new Interruption(change)).Options;
        return new CoralDbContext(options);
    }

    private sealed class Interruption(Func<CoralDbContext, Task> change) : Microsoft.EntityFrameworkCore.Diagnostics.SaveChangesInterceptor
    {
        private bool _done;

        public override async ValueTask<Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int>> SavingChangesAsync(
            Microsoft.EntityFrameworkCore.Diagnostics.DbContextEventData eventData,
            Microsoft.EntityFrameworkCore.Diagnostics.InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (!_done)
            {
                _done = true;
                await change((CoralDbContext)eventData.Context!);
            }
            return result;
        }
    }

    [Fact]
    public async Task ASaveBetweenTheSearchsReadAndItsSave_IsKept()
    {
        await Start();
        await Mixes().Make([Mix]);
        var search = (await Searches().NextAsync(default))!;
        await InterruptedBy(async _ => Assert.Equal(MixOutcome.Done,
            await Save(await Get(), [new() { Start = 0, Artist = "Mira Holt", Title = "Two Rivers" }]))).SaveAsync(search, Found);
        Assert.Equal("0 Two Rivers!", Lines(await Get()));
    }

    [Fact]
    public async Task RemovingTheTracklistDuringTheSearch_StaysRemoved_AndComesBackWhole()
    {
        var mix = await Searched();
        await Save(mix, mix.Tunes.Select(Sent).Take(1));
        await Mixes().FindAgain(Mix);
        var search = (await Searches().NextAsync(default))!;
        await InterruptedBy(async _ => Assert.Equal(MixOutcome.Done, await Mixes().Hide(Mix))).SaveAsync(search, Found);
        Db.ChangeTracker.Clear();
        Assert.Null(await Mixes().Get(Mix));
        Assert.Equal(MixState.Removed, (await Db.MixTracklists.AsNoTracking().SingleAsync()).State);
        // Undo of a hidden offer never deletes a removed tracklist
        await Mixes().OfferAgain(Mix);

        await Mixes().Make([Mix]);
        var back = await Get();
        Assert.Equal((MixState.Ready, $"0 {Tune.Title}"), (back.State, Lines(back)));
    }

    [Theory]
    [InlineData(MixState.Learning, MixState.Ready)]
    [InlineData(MixState.Waiting, MixState.Ready)]
    [InlineData(MixState.Failed, MixState.Ready)]
    [InlineData(MixState.SearchFailed, MixState.Ready)]
    [InlineData(MixState.Searching, MixState.Searching)]
    public async Task ASave_EndsTheWait(MixState before, MixState after)
    {
        var mix = await Searched();
        await Db.MixTracklists.ExecuteUpdateAsync(s => s.SetProperty(m => m.State, before));
        await Save(mix, mix.Tunes.Select(Sent));
        Assert.Equal(after, (await Get()).State);
    }

    [Theory]
    [InlineData(MixState.Learning, false, MixState.Learning)]
    [InlineData(MixState.Waiting, true, MixState.Waiting)]
    [InlineData(MixState.Failed, true, MixState.Waiting)]
    [InlineData(MixState.SearchFailed, true, MixState.Waiting)]
    [InlineData(MixState.Searching, true, MixState.Searching)]
    public async Task UndoOfAnImportBeforeTheFirstSearchEnded_AsksForTheSearchAgain(MixState before, bool learned, MixState after)
    {
        _learned = learned;
        await Start();
        await Mixes().Make([Mix]);
        await Db.MixTracklists.ExecuteUpdateAsync(s => s.SetProperty(m => m.State, before));
        await Save(await Get(), [new() { Start = 0, Artist = "Mira Holt", Title = "Two Rivers" }]);
        await _queue.WaitAsync(default); // Make woke the worker
        var woken = _queue.WaitAsync(default);

        Assert.Equal(MixOutcome.Done, await Save(await Get(), [], undo: true, edited: false));

        var mix = await Get();
        Assert.Equal((after, false, 0), (mix.State, mix.Edited, mix.Tunes.Count));
        if (before != MixState.Searching) await woken.WaitAsync(TimeSpan.FromSeconds(1));
    }

    [Theory]
    [InlineData(MixState.Searching, false, MixState.Waiting)]
    [InlineData(MixState.Searching, true, MixState.Ready)]
    [InlineData(MixState.Waiting, true, MixState.Ready)]
    [InlineData(MixState.Learning, true, MixState.Learning)]
    public async Task AfterARestart_OnlyListsNobodyEditedAreSearchedAgain(MixState before, bool edited, MixState after)
    {
        await Searched();
        await Db.MixTracklists.ExecuteUpdateAsync(s => s.SetProperty(m => m.State, before).SetProperty(m => m.Edited, edited));
        await Searches().RecoverAsync(default);
        Assert.Equal(after, (await Get()).State);
    }

    [Fact]
    public async Task Import_FindsTheTunesInTheLibrary_AndSavesNothing()
    {
        var mix = await Searched();
        var artist = (await Db.TunesAsync([Tune.Id]))[Tune.Id].Artist;
        var read = (await Mixes().Import(Mix, $"00:00 {artist.ToUpperInvariant()} - Lil’ Souljah\n05:00 {artist} - lil souljah\n10:00 Someone - Lil Souljah\nno time"))!;
        Assert.Equal([Tune.Id, Tune.Id, null], read.Tunes.Select(t => t.Track?.Id));
        Assert.Equal(1, read.WithoutTime);
        Assert.Equal(Lines(mix), Lines(await Get()));
        Assert.StartsWith("00:00 ", await Mixes().Text(Mix));
    }

    [Fact]
    public async Task Import_TriesTheNameWithoutItsLabel_AndAMaybeStaysOne()
    {
        await Searched();
        var artist = (await Db.TunesAsync([Tune.Id]))[Tune.Id].Artist;
        var read = (await Mixes().Import(Mix, $"[00:00] {artist} - {Tune.Title} [Tidewater]\n[05:00] {artist} - {Tune.Title} [VIP]\n10:00 Mira Holt - Two Rivers (?) [Tidewater]"))!;
        Assert.Equal([(Tune.Id, Tune.Title, false), (null, $"{Tune.Title} [VIP]", false), (null, "Two Rivers", true)],
            read.Tunes.Select(t => (t.Track?.Id, t.Title!, t.Maybe)));
        Assert.EndsWith("(?)", await Mixes().Text(Mix)); // the last tune is a "Maybe"
    }

    private MixFiles Files() => new(Db, _events);

    /// <summary>What a scan does with a moved file: the old track goes, a new one comes.</summary>
    private async Task<Guid> Move(string path, decimal size = 1000)
    {
        var old = await Db.Tracks.AsNoTracking().Include(t => t.AudioFile).FirstOrDefaultAsync(t => t.Id == Mix);
        if (old != null) await Db.Tracks.Where(t => t.Id == Mix).ExecuteDeleteAsync();
        var believe = TestDatabase.Believe;
        var track = new Track
        {
            Id = Guid.NewGuid(), Title = "Night Ferry", AlbumId = believe.AlbumId, DurationInSeconds = Hour,
            AudioFile = new AudioFile { FilePath = path, FileSizeInBytes = size, LibraryId = believe.AudioFile.LibraryId, AudioMetadataId = believe.AudioFile.AudioMetadataId },
        };
        Db.Tracks.Add(track);
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();
        return track.Id;
    }

    private async Task<string?> After(Guid trackId) => await Mixes().Get(trackId) is { } mix ? Lines(mix) : null;

    [Theory]
    [InlineData("/music/other/night-ferry.mp3")]
    [InlineData("/music/mixes/renamed.mp3")]
    public async Task AMovedMix_KeepsItsTracklist(string path)
    {
        var mix = await Searched();
        await Save(mix, mix.Tunes.Select(Sent).Take(1));
        var moved = await Move(path);
        await Files().FollowAsync();
        Assert.Equal($"0 {Tune.Title}", await After(moved));
        await _events.Received().Changed(moved);
    }

    [Fact]
    public async Task ADriveThatWasAway_BringsTheTracklistBack()
    {
        await Searched();
        await Db.Tracks.Where(t => t.Id == Mix).ExecuteDeleteAsync();
        await Files().FollowAsync();
        Assert.Empty((await Mixes().List()).Mixes);
        var back = await Move("/music/mixes/night-ferry.mp3");
        await Files().FollowAsync();
        Assert.NotNull(await After(back));
    }

    [Fact]
    public async Task OfTwoFilesOfTheSameSize_TheOneWithItsNameIsTheMix()
    {
        await Searched();
        await Move("/music/a/copy.mp3");
        var moved = await Move("/music/b/night-ferry.mp3");
        await Files().FollowAsync();
        Assert.NotNull(await After(moved));
    }

    [Fact]
    public async Task TagsEditedInPlace_ThenMoved()
    {
        await Searched();
        await Db.AudioFiles.Where(f => f.FileSizeInBytes == 1000).ExecuteUpdateAsync(s => s.SetProperty(f => f.FileSizeInBytes, 1234));
        await Files().FollowAsync();
        var moved = await Move("/music/other/new-name.mp3", 1234);
        await Files().FollowAsync();
        Assert.NotNull(await After(moved));
    }

    [Fact]
    public async Task TagsEditedAndMoved_BetweenTwoScans()
    {
        await Searched();
        var moved = await Move("/music/other/night-ferry.mp3", 5678);
        await Files().FollowAsync();
        Assert.NotNull(await After(moved));
    }

    [Fact]
    public async Task ALineWhoseTuneMoved_FindsItAgainByItsName()
    {
        await Searched();
        var info = (await Db.TunesAsync([Tune.Id]))[Tune.Id];
        await Db.MixTunes.Where(t => t.TrackId == Tune.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.TrackId, (Guid?)null).SetProperty(t => t.Artist, info.Artist));
        await Files().FollowAsync();
        Assert.Equal(Tune.Id, (await Get()).Tunes[0].Track?.Id);
    }
}
