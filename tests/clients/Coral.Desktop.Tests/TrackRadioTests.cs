using Avalonia.Headless.XUnit;
using System.Net;
using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;
using NSubstitute.ExceptionExtensions;

namespace Coral.Desktop.Tests;

/// <summary>Track radio on desktop (plan 120): Start radio, its toasts, Playing from and the hub mapping.</summary>
public class TrackRadioTests
{
    private readonly Player _player;
    private readonly ShellViewModel _shell;
    private readonly ICoralApi _api = Make.Api();
    private readonly SimpleTrackDto _seed = Make.Track("Lil Souljah (feat. Slay)");

    public TrackRadioTests()
    {
        _player = new Player(new FakeEngine(), () => _shell?.Api) { Autoplay = false };
        _shell = new ShellViewModel(_player, new SessionStore(Path.Combine(TestTemp.Root, "coral-radio-tests", Guid.NewGuid().ToString("N"))), null)
        {
            Api = _api,
        };
    }

    private static IReadOnlyList<string> Labels(IReadOnlyList<MenuEntry> menu) => menu.Select(m => m.IsSeparator ? "—" : m.Label).ToList();

    private List<SimpleTrackDto> Radio(int similar)
    {
        var list = new List<SimpleTrackDto> { _seed };
        list.AddRange(Enumerable.Range(1, similar).Select(i => Make.Track($"Like {i}")));
        _api.RadioForTrack(_seed.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>(list));
        return list;
    }

    private MenuEntry StartRadioEntry() => _shell.TrackMenu(new TrackTarget(_seed)).Single(e => e.Label == "Start radio");

    private void PlaySomethingElse()
    {
        _player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(Make.Track("B"), null)], 1,
            new PlaybackContext(PlaybackContextKind.Tracks, Guid.Empty));
    }

    [Fact]
    public void StartRadioComesRightAfterAddToQueue()
    {
        var labels = Labels(_shell.TrackMenu(new TrackTarget(_seed))).ToList();
        Assert.Equal(labels.IndexOf("Add to queue") + 1, labels.IndexOf("Start radio"));
        Assert.False(StartRadioEntry().Greyed);
    }

    [Fact]
    public void QueueAndUpNextRowsHaveNoStartRadio()
    {
        Assert.DoesNotContain("Start radio", Labels(_shell.TrackMenu(new TrackTarget(_seed, QueueId: Guid.NewGuid()))));
        _player.Play([new QueueItem(Make.Track("A"), null), new QueueItem(_seed, null)]);
        _shell.NowPlaying.Refresh();
        var row = _shell.NowPlaying.UpNext.Single(r => r.Title == _seed.Title);
        Assert.DoesNotContain("Start radio", Labels(_shell.TrackMenu(row.Target)));
    }

    [Fact]
    public void ThePlayerBarMenuHasNoStartRadio()
    {
        Assert.DoesNotContain("Start radio", Labels(_shell.PlayerBarMenu(_seed)));
    }

    [Fact]
    public async Task StartRadioReplacesTheQueuePlaysTheSeedAndTurnsShuffleOff()
    {
        var radio = Radio(12);
        _player.Shuffle = true;
        PlaySomethingElse();

        await _shell.StartRadio(_seed);

        Assert.False(_player.Shuffle);
        Assert.Equal(radio.Select(t => t.Id), _player.Queue.Select(q => q.Track.Id));
        Assert.Equal(_seed.Id, _player.Current?.Track.Id);
        Assert.Equal(new PlaybackContext(PlaybackContextKind.Radio, _seed.Id, _seed.Title), _player.Context);
        Assert.Null(_shell.Toast);
    }

    [Fact]
    public async Task TheMenuEntryStartsTheRadio()
    {
        Radio(3);
        StartRadioEntry().Pick!();
        await Task.Yield();
        await _api.Received(1).RadioForTrack(_seed.Id, Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound, "No similar tracks yet")]
    [InlineData(HttpStatusCode.ServiceUnavailable, "Can’t start radio. Try again.")]
    [InlineData(HttpStatusCode.InternalServerError, "Can’t start radio. Try again.")]
    public async Task AFailureLeavesTheQueueAndSaysWhy(HttpStatusCode status, string text)
    {
        _api.RadioForTrack(_seed.Id, Arg.Any<CancellationToken>())
            .ThrowsAsync(new CoralApiException(new ApiError { Error = "nope" }, status));
        PlaySomethingElse();
        var queue = _player.Queue.Select(q => q.Id).ToList();
        var context = _player.Context;

        await _shell.StartRadio(_seed);

        Assert.Equal(queue, _player.Queue.Select(q => q.Id));
        Assert.Equal(context, _player.Context);
        Assert.Equal(text, _shell.Toast?.Line);
        Assert.False(_shell.Toast!.HasUndo);
        Assert.False(_shell.Toast.HasIcon);
        Assert.Equal(_shell.AlbumArt(_seed.Album.Id), _shell.Toast.Cover);
    }

    [Fact]
    public async Task AnEmptyRadioCountsAsNoSimilarTracks()
    {
        _api.RadioForTrack(_seed.Id, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<SimpleTrackDto>>([]));
        PlaySomethingElse();
        var queue = _player.Queue.Select(q => q.Id).ToList();

        await _shell.StartRadio(_seed);

        Assert.Equal(queue, _player.Queue.Select(q => q.Id));
        Assert.Equal("No similar tracks yet", _shell.Toast?.Line);
    }

    [Fact]
    public async Task AnUnreachableServerSaysCantStartAndGoesOffline()
    {
        _api.RadioForTrack(_seed.Id, Arg.Any<CancellationToken>())
            .ThrowsAsync(CoralApiException.UnreachableServer(new HttpRequestException("down")));

        await _shell.StartRadio(_seed);

        Assert.True(_shell.Offline);
        Assert.Equal("Can’t start radio. Try again.", _shell.Toast?.Line);
    }

    // On the UI thread: other tests' windows listen to the same DownloadStore.Current.
    [AvaloniaFact]
    public async Task OfflineTheEntryIsGreyedAndItsClickSaysYoureOffline()
    {
        _shell.Offline = true;
        var entry = StartRadioEntry();
        Assert.True(entry.Greyed);
        Assert.NotNull(entry.Pick);

        await _shell.StartRadio(_seed);

        await _api.DidNotReceive().RadioForTrack(Arg.Any<Guid>(), Arg.Any<CancellationToken>());
        Assert.Equal("You’re offline", _shell.Toast?.Line);
        Assert.Equal("You can start a radio when you’re back online.", _shell.Toast!.Detail);
        Assert.True(_shell.Toast.HasIcon);
    }

    [Fact]
    public async Task PlayingFromNamesTheRadioAndOpensTheAlbum()
    {
        Radio(4);
        await _shell.StartRadio(_seed);

        var place = _shell.PlayingFromPlace();
        Assert.Equal("Lil Souljah (feat. Slay) radio", place?.Name);
        _shell.NowPlaying.Refresh();
        Assert.Equal("Playing from Lil Souljah (feat. Slay) radio", _shell.NowPlaying.PlayingFromTip);
        _shell.OpenPlayingFrom();
        Assert.Equal(_seed.Album.Id, Assert.IsType<AlbumPageViewModel>(_shell.CurrentPage).Id);
        // The next track's album opens once it plays.
        _player.Next();
        _shell.OpenPlayingFrom();
        Assert.Equal(_player.Current!.Track.Album.Id, Assert.IsType<AlbumPageViewModel>(_shell.CurrentPage).Id);
    }

    [Fact]
    public void TheHubGetsANamelessOtherWithTheSeed()
    {
        var hub = Player.Hub(new PlaybackContext(PlaybackContextKind.Radio, _seed.Id, _seed.Title));
        Assert.Equal(new PlaybackContextDto(HubContextKind.Other, _seed.Id), hub);
        Assert.Null(Player.FromHub(hub));
    }

    [Fact]
    public async Task OnAnotherDeviceItSendsShuffleOffThenPlayTracks()
    {
        var radio = Radio(2);
        var sent = new List<PlaybackCommandDto>();
        _player.Remote = sent.Add;
        _player.Shuffle = true; // a remote's own shuffle, mirrored
        sent.Clear();

        await _shell.StartRadio(_seed);

        Assert.Equal([PlaybackCommandKind.SetShuffle, PlaybackCommandKind.PlayTracks], sent.Select(c => c.Kind));
        Assert.False(sent[0].On);
        Assert.Equal(radio.Select(t => t.Id), sent[1].TrackIds);
        Assert.Equal(0, sent[1].StartIndex);
        Assert.Equal(new PlaybackContextDto(HubContextKind.Other, _seed.Id), sent[1].Context);
    }

    private static readonly JsonSerializerOptions HubJson = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    [Theory]
    [InlineData("\"Radio\"")]
    [InlineData("\"SomethingNew\"")]
    [InlineData("\"42\"")]
    [InlineData("42")]
    [InlineData("{}")]
    public void UnknownHubKindsReadAsOther(string kind)
    {
        var dto = JsonSerializer.Deserialize<PlaybackContextDto>($$"""{"kind":{{kind}},"id":null,"name":"x"}""", HubJson);
        Assert.Equal(HubContextKind.Other, dto!.Kind);
        Assert.Equal("x", dto.Name);
    }

    [Fact]
    public void KnownHubKindsStillRoundTrip()
    {
        foreach (var kind in Enum.GetValues<HubContextKind>())
        {
            var json = JsonSerializer.Serialize(new PlaybackContextDto(kind), HubJson);
            Assert.Contains($"\"{kind}\"", json);
            Assert.Equal(kind, JsonSerializer.Deserialize<PlaybackContextDto>(json, HubJson)!.Kind);
        }
        Assert.Equal(HubContextKind.Favorites, JsonSerializer.Deserialize<PlaybackContextDto>("""{"kind":"favorites"}""", HubJson)!.Kind);
        Assert.Equal(HubContextKind.Album, JsonSerializer.Deserialize<PlaybackContextDto>("""{"kind":1}""", HubJson)!.Kind);
    }

    [Fact]
    public void AStateWithAnUnknownContextKindStillReads()
    {
        var json = """{"kind":"Radio","id":"5b0e6e9e-4d0a-4b8e-9d55-0d2f1d4b7c11"}""";
        var dto = JsonSerializer.Deserialize<PlaybackContextDto>(json, HubJson);
        Assert.Null(Player.FromHub(dto));
    }
}
