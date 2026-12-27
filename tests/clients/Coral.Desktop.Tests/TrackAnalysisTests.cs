using System.Text.Json;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using NSubstitute;

namespace Coral.Desktop.Tests;

/// <summary>Key, BPM and mood (plan 320): the notation switch, the saved settings, Track details and a track without analysis.</summary>
public class TrackAnalysisTests
{
    private readonly string _root = Path.Combine(TestTemp.Root, "coral-key-bpm-" + Guid.NewGuid().ToString("N"));
    private readonly ICoralApi _api = Make.Api(admin: true);

    private ShellViewModel Start()
    {
        ShellViewModel? shell = null;
        var player = new Player(new FakeEngine(), () => shell?.Api) { Autoplay = false };
        shell = new ShellViewModel(player, new SessionStore(Path.Combine(_root, "s")), null, new PreferencesStore(Path.Combine(_root, "p"))) { Api = _api };
        return shell;
    }

    private static SimpleTrackDto Tagged => Make.Track("Tagged") with
    {
        Key = new TrackKeyDto { Camelot = "8A", Name = "A minor", Source = MusicalKeySource.Tag }, Bpm = 174, BpmSource = BpmSource.Tag,
        Mood = new TrackMoodDto { Aggressive = 0.18, Relaxed = 0.64, Happy = 0.42 }, Valence = 5.8, Energy = 6.6,
    };

    private static SimpleTrackDto Estimated => Make.Track("Estimated") with
    {
        Key = new TrackKeyDto { Camelot = "3B", Name = "Db major", Source = MusicalKeySource.Estimated }, Bpm = 173.6, BpmSource = BpmSource.Estimated,
    };

    private static SimpleTrackDto Bare => Make.Track("Bare");

    private static List<string> Labels(IReadOnlyList<MenuEntry> menu) => menu.Select(m => m.IsSeparator ? "—" : m.Label).ToList();

    [Fact]
    public async Task TrackDetails_ShowTheFormatAtOnce_AndTheRestWhenTheServerAnswers()
    {
        var shell = Start();
        var track = Bare with { Format = new AudioFormatDto { Codec = "opus", Bitrate = 1411, SampleRate = 22050, Channels = 1 } };
        var answer = new TaskCompletionSource<TrackFileInfoDto>();
        _api.TrackFileInfo(track.Id, Arg.Any<CancellationToken>()).Returns(answer.Task);
        shell.ShowTrackDetails(track);
        var details = Assert.IsType<TrackDetailsDialog>(shell.Modal);
        DetailRow[] format = [new("Format", "Opus · Lossy"), new("Bitrate", "1,411 kbps"), new("Sample rate", "22.05kHz"), new("Channels", "Mono")];
        Assert.Equal(format, details.FileRows);
        Assert.Empty(details.FileNames);

        answer.SetResult(new TrackFileInfoDto { FileName = "a.opus", SizeInBytes = 3_240_000 });
        for (var i = 0; i < 100 && details.File is null; i++) await Task.Delay(10);
        Assert.Equal([.. format, new DetailRow("Size", "3.2 MB")], details.FileRows);
        // No MD5, and no folder for a user who is no admin
        Assert.Equal([new DetailRow("Filename", "a.opus")], details.FileNames);
    }

    [Fact]
    public void TrackDetails_WithNothingKnownOfTheFile_HaveNoFileList()
    {
        _api.TrackFileInfo(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromException<TrackFileInfoDto>(new HttpRequestException("gone")));
        var shell = Start();
        shell.ShowTrackDetails(Bare with { Format = new AudioFormatDto { Bitrate = 0, SampleRate = 0 } });
        Assert.False(Assert.IsType<TrackDetailsDialog>(shell.Modal).HasFile);
    }

    [Fact]
    public void TheSettingsStartOffWithCamelot()
    {
        var info = Start().TrackInfo;
        Assert.False(info.ShowKey);
        Assert.False(info.ShowBpm);
        Assert.False(info.Any);
        Assert.Equal(KeyNotation.Camelot, info.Notation);
        Assert.Equal("Camelot", info.NotationName);
        Assert.Equal(48, info.KeyWidth);
    }

    [Fact]
    public void TheNotationSwitchChangesEveryRowsKeyAndTheColumnWidth()
    {
        var shell = Start();
        var settings = new SettingsPageViewModel(shell);
        var info = shell.TrackInfo;
        var rows = new[] { Tagged, Estimated, Bare };
        string[] Keys() => rows.Select(t => MusicalKey.KeyText(t, info.Notation)).ToArray();
        Assert.Equal(["8A", "≈ 3B", ""], Keys());

        var changed = new List<string?>();
        info.PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        var menu = settings.NotationMenu();
        Assert.Equal(["Camelot", "Traditional"], Labels(menu));
        Assert.Equal(["8A", "A minor"], menu.Select(m => m.Detail));
        Assert.Equal([true, false], menu.Select(m => m.Checked));
        menu[1].Pick!();

        // One change on the shared object: every row bound to it redraws at once.
        Assert.Equal(KeyNotation.Traditional, info.Notation);
        Assert.Contains(nameof(TrackColumns.Notation), changed);
        Assert.Contains(nameof(TrackColumns.KeyWidth), changed);
        Assert.Equal(["A minor", "≈ Db major", ""], Keys());
        Assert.Equal(80, info.KeyWidth);
        Assert.Equal("Traditional", info.NotationName);
        Assert.Equal([false, true], settings.NotationMenu().Select(m => m.Checked));
    }

    [Fact]
    public void TheSettingsAreSavedOnThisComputer()
    {
        var first = Start();
        first.TrackInfo.ShowKey = true;
        first.TrackInfo.ShowBpm = true;
        first.TrackInfo.Notation = KeyNotation.Traditional;
        var saved = new PreferencesStore(Path.Combine(_root, "p")).Load();
        Assert.True(saved.ShowKey);
        Assert.True(saved.ShowBpm);
        Assert.Equal(KeyNotation.Traditional, saved.KeyNotation);

        var next = Start().TrackInfo;
        Assert.True(next.ShowKey && next.ShowBpm && next.Any);
        Assert.Equal(KeyNotation.Traditional, next.Notation);
    }

    [Fact]
    public void OlderPrefsWithoutTheSettingsLoadTheDefaults()
    {
        Directory.CreateDirectory(Path.Combine(_root, "p"));
        File.WriteAllText(Path.Combine(_root, "p", "prefs.json"), """{"appearance":2,"bitrate":320}""");
        var info = Start().TrackInfo;
        Assert.False(info.ShowKey || info.ShowBpm);
        Assert.Equal(KeyNotation.Camelot, info.Notation);
    }

    [Fact]
    public void ATrackWithoutAnalysisHasEmptyCellsAndUnknownDetails()
    {
        Assert.Equal("", MusicalKey.KeyText(Bare, KeyNotation.Camelot));
        Assert.Null(MusicalKey.KeyLabel(Bare, KeyNotation.Camelot));
        Assert.Equal("", MusicalKey.BpmText(Bare));
        Assert.Null(MusicalKey.BpmLabel(Bare));
        Assert.Equal("Actions: Shift+F10", MusicalKey.RowDescription(Bare, true, true, KeyNotation.Camelot));

        var d = new TrackDetailsDialog(Bare, null, KeyNotation.Camelot);
        Assert.Equal([new DetailRow("Key", "Unknown"), new DetailRow("BPM", "Unknown")], d.Rows);
        Assert.False(d.HasEstimate);
        Assert.False(d.HasMood);
        Assert.Empty(d.Mood);
    }

    [Fact]
    public void ZeroBpmIsUnknown() => Assert.Null(MusicalKey.Bpm(Bare with { Bpm = 0, BpmSource = BpmSource.Tag }));

    [Fact]
    public void TaggedValuesReadPlainly()
    {
        Assert.Equal("8A", MusicalKey.KeyText(Tagged, KeyNotation.Camelot));
        Assert.Equal("Key A minor", MusicalKey.KeyLabel(Tagged, KeyNotation.Traditional));
        Assert.Equal("174 BPM", MusicalKey.BpmText(Tagged));
        Assert.Equal("Key 8A. 174 BPM. Actions: Shift+F10", MusicalKey.RowDescription(Tagged, true, true, KeyNotation.Camelot));
        Assert.Equal("174 BPM. Actions: Shift+F10", MusicalKey.RowDescription(Tagged, false, true, KeyNotation.Camelot));
        Assert.Equal("Key A minor. Actions: Shift+F10", MusicalKey.RowDescription(Tagged, true, false, KeyNotation.Traditional));
    }

    [Fact]
    public void EstimatedValuesCarryTheMark()
    {
        Assert.Equal("≈ 3B", MusicalKey.KeyText(Estimated, KeyNotation.Camelot));
        Assert.Equal("Estimated key 3B", MusicalKey.KeyLabel(Estimated, KeyNotation.Camelot));
        Assert.Equal("≈ 174 BPM", MusicalKey.BpmText(Estimated));
        Assert.Equal("Estimated 174 BPM", MusicalKey.BpmLabel(Estimated));

        var camelot = new TrackDetailsDialog(Estimated, null, KeyNotation.Camelot);
        Assert.Equal([new DetailRow("Key", "≈ 3B · Db major"), new DetailRow("BPM", "≈ 174")], camelot.Rows);
        Assert.True(camelot.HasEstimate);
        Assert.Equal("≈ Db major · 3B", new TrackDetailsDialog(Estimated, null, KeyNotation.Traditional).Rows[0].Value);
    }

    [Fact]
    public void TrackDetailsShowsTheMoodsThenValenceAndEnergyOnTheirScale()
    {
        var d = new TrackDetailsDialog(Tagged, null, KeyNotation.Camelot);
        Assert.Equal([new DetailRow("Key", "8A · A minor"), new DetailRow("BPM", "174")], d.Rows);
        Assert.False(d.HasEstimate);
        Assert.Equal(
            [new MoodRow("Aggressive", 18), new MoodRow("Relaxed", 64), new MoodRow("Happy", 42), new MoodRow("Valence", 60), new MoodRow("Energy", 70)],
            d.Mood);
        Assert.Equal("18%", d.Mood[0].Text);
        Assert.Equal(21.6, d.Mood[0].FillWidth, 3);

        // A row only for a known value: energy alone, with no mood scores.
        var energyOnly = new TrackDetailsDialog(Bare with { Energy = 9.4 }, null, KeyNotation.Camelot);
        Assert.Equal([new MoodRow("Energy", 100)], energyOnly.Mood);
        Assert.True(energyOnly.HasMood);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(5, 50)]
    [InlineData(9, 100)]
    [InlineData(0.2, 0)]
    [InlineData(9.8, 100)]
    public void ValenceAndEnergyArePlacesOnTheOneToNineScale(double value, int percent) =>
        Assert.Equal(percent, MusicalKey.ScalePercent(value));

    [Fact]
    public async Task TrackDetailsIsInTheTrackAndPlayerMenusAndAsksOnlyForTheFile()
    {
        var shell = Start();
        await shell.LoadSidebar(); // signs in as an admin, so Analyse again shows
        var t = Tagged;
        var menu = shell.TrackMenu(new TrackTarget(t));
        var labels = Labels(menu);
        Assert.Equal(labels.IndexOf("Track details") + 1, labels.IndexOf("Edit tags"));
        Assert.Equal(labels.IndexOf("Edit tags") + 1, labels.IndexOf("Analyse again"));
        Assert.Equal("—", labels[labels.IndexOf("Track details") - 1]);
        Assert.Contains("Track details", Labels(shell.PlayerBarMenu(t)));
        // A queue row has it too.
        Assert.Contains("Track details", Labels(shell.TrackMenu(new TrackTarget(t, Guid.NewGuid()))));

        _api.ClearReceivedCalls();
        shell.TrackInfo.Notation = KeyNotation.Traditional;
        menu.First(m => m.Label == "Track details").Pick!();
        var d = Assert.IsType<TrackDetailsDialog>(shell.Modal);
        Assert.Same(t, d.Track);
        // The notation at the time it opened orders the key.
        Assert.Equal("A minor · 8A", d.Rows[0].Value);
        // Of the calls that return a Task (Resolve only builds the cover's URL)
        Assert.Equal([nameof(ICoralApi.TrackFileInfo)], _api.ReceivedCalls().Select(c => c.GetMethodInfo())
            .Where(m => typeof(Task).IsAssignableFrom(m.ReturnType)).Select(m => m.Name));
    }

    [Fact]
    public void TheNewFieldsDecode()
    {
        var json = JsonSerializer.Serialize(Tagged with { Bpm = 128.4, BpmSource = BpmSource.Estimated, Valence = 3.25, Energy = 7.5 }, CoralApi.Json);
        Assert.Contains("\"bpmSource\":\"Estimated\"", json);
        var back = JsonSerializer.Deserialize<SimpleTrackDto>(json, CoralApi.Json)!;
        Assert.Equal(128.4, back.Bpm);
        Assert.Equal(BpmSource.Estimated, back.BpmSource);
        Assert.Equal(3.25, back.Valence);
        Assert.Equal(7.5, back.Energy);
    }
}
