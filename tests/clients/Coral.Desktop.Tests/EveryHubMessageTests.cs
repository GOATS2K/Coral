using System.Reflection;
using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.ViewModels;

namespace Coral.Desktop.Tests;

/// <summary>
/// Sends every message and every command of the playback hub with what other devices and servers can get wrong, from another
/// thread as SignalR does. None may end the app. A new message or command is covered, or fails here until it has cases.
/// </summary>
[Collection(nameof(Snapshots))]
public class EveryHubMessageTests
{
    private static readonly Guid Here = Guid.NewGuid();
    private static readonly Guid There = Guid.NewGuid();
    private static readonly SimpleTrackDto A = Make.Track("A");
    private static readonly SimpleTrackDto B = Make.Track("B");
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();

    private sealed record Case(string Name, object? Value);

    private static QueueItemDto Item(Guid id, SimpleTrackDto? track) => new(id, track?.Id ?? Guid.NewGuid(), false, null, track);

    private static PlaybackStateDto State(Guid? active, Guid? current = null, long revision = 9, bool shuffle = false) => new(revision, active, revision,
        current ?? First, null, true, 0, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, shuffle, [First, First, Second], HubRepeatMode.Off, true, 0.5, null);

    /// <summary>The message as JSON with no fields: lists and objects are null.</summary>
    private static object? Empty(Type t) => JsonSerializer.Deserialize("{}", t, new JsonSerializerOptions(JsonSerializerDefaults.Web));

    private static readonly IReadOnlyList<Case> Queues =
    [
        new("a track twice", new PlaybackQueueDto(9, [Item(First, A), Item(Second, A), Item(Guid.NewGuid(), B)])),
        new("an item id twice", new PlaybackQueueDto(9, [Item(First, A), Item(First, B), Item(First, A), Item(Second, B)])),
        new("a track the server doesn't have", new PlaybackQueueDto(9, [Item(First, null), Item(Second, B)])),
        new("a track with no album", new PlaybackQueueDto(9, [Item(First, A with { Album = null! }), Item(Second, B)])),
        new("an empty queue", new PlaybackQueueDto(9, [])),
        new("no entries", new PlaybackQueueDto(9, null!)),
        new("an empty entry", new PlaybackQueueDto(9, [null!, Item(Second, B)])),
        new("nothing", null),
    ];

    private static IEnumerable<Case> States()
    {
        foreach (var active in new Guid?[] { Here, There, null })
        {
            var who = active == Here ? "here" : active == There ? "there" : "nowhere";
            yield return new($"playing {who}", State(active, shuffle: true));
            yield return new($"an unknown entry {who}", State(active, Guid.NewGuid()));
            yield return new($"an empty interlude {who}", State(active) with { Interlude = Item(First, null) });
            yield return new($"an interlude with the entry's id {who}", State(active) with { Interlude = Item(First, B) });
            yield return new($"a position before the start {who}", State(active) with { PositionMs = -5000, Volume = 9 });
        }
        yield return new("no fields", Empty(typeof(PlaybackStateDto)));
        yield return new("nothing", null);
    }

    private static IEnumerable<Case> Commands() => Enum.GetValues<PlaybackCommandKind>().SelectMany(kind => new Case[]
    {
        new($"{kind}, no fields", new PlaybackCommandDto(kind)),
        new($"{kind}, everything twice", new PlaybackCommandDto(kind, -5, First, First, [First, First], [A.Id, B.Id, A.Id], 2, null, true, HubRepeatMode.One, 5, [A, B, A])),
        new($"{kind}, below the list", new PlaybackCommandDto(kind, TrackIds: [A.Id], StartIndex: -3, Tracks: [A])),
        new($"{kind}, past the list", new PlaybackCommandDto(kind, ItemId: Second, AfterItemId: Guid.NewGuid(), TrackIds: [A.Id], StartIndex: 99, Tracks: [A])),
        new($"{kind}, unknown ids", new PlaybackCommandDto(kind, ItemId: Guid.NewGuid(), ItemIds: [Guid.NewGuid()], TrackIds: [Guid.NewGuid()], StartIndex: 0, Tracks: [])),
        new($"{kind}, an empty track", new PlaybackCommandDto(kind, TrackIds: [A.Id], Tracks: [null!])),
    }).Append(new("nothing", null));

    private static IEnumerable<Case> Messages(Type t) =>
        t == typeof(PlaybackQueueDto) ? Queues
        : t == typeof(PlaybackStateDto) ? States()
        : t == typeof(PlaybackCommandDto) ? Commands()
        : t == typeof(TakeOverDto) ? Queues.SelectMany(q => new[] { true, false }.Select(play =>
                new Case($"{q.Name}, play {play}", new TakeOverDto(State(Here, shuffle: true), (PlaybackQueueDto)q.Value!, play))))
            .Append(new("no fields", Empty(t))).Append(new("nothing", null))
        : t == typeof(IReadOnlyList<PlaybackDeviceDto>) ? [new("none", Array.Empty<PlaybackDeviceDto>()), new("an empty one", new PlaybackDeviceDto[] { null! }), new("nothing", null)]
        : t == typeof(TransferFailedDto) || t == typeof(PlaybackProblemDto) ? [new("no fields", Empty(t)), new("nothing", null)]
        : t == typeof(Exception) ? [new("closed", null), new("dropped", new IOException("down"))]
        : throw new NotSupportedException($"A new kind of hub message, {t.Name}: give it cases here.");

    [AvaloniaTheory]
    [InlineData("mirroring")]
    [InlineData("playing")]
    [InlineData("idle")]
    public async Task No_message_ends_the_app(string before)
    {
        var problems = new List<string>();
        var at = "";
        void Seen(object sender, DispatcherUnhandledExceptionEventArgs e)
        {
            e.Handled = true;
            problems.Add($"{at}: {e.Exception}");
        }
        Dispatcher.UIThread.UnhandledException += Seen;
        try
        {
            foreach (var method in typeof(IPlaybackHubEvents).GetMethods())
            {
                var takes = method.GetParameters() is [var p] ? p.ParameterType : null;
                foreach (var message in takes is null ? [new Case("", null)] : Messages(takes))
                {
                    at = $"{method.Name}, {message.Name}, {before}";
                    var (shell, _) = await Shell(before);
                    await Send(() => method.Invoke(shell.PlayOn, takes is null ? null : [message.Value]));
                    // What it left still works: Shuffle off, Next, and the queue as the page shows it.
                    await Send(() => ((IPlaybackHubEvents)shell.PlayOn).ExecuteCommand(new PlaybackCommandDto(PlaybackCommandKind.SetShuffle, On: false)));
                    shell.Player.Next();
                    shell.NowPlaying.Refresh();
                    await Pump();
                }
            }
        }
        catch (Exception e)
        {
            problems.Add($"{at} threw: {e}");
        }
        finally
        {
            Dispatcher.UIThread.UnhandledException -= Seen;
        }
        Assert.True(problems.Count == 0, string.Join("\n\n", problems.Take(20)));
    }

    [AvaloniaTheory]
    [InlineData("mirroring")]
    [InlineData("playing")]
    public async Task A_message_that_fails_leaves_the_player_and_asks_for_the_state_again(string before)
    {
        var (shell, hub) = await Shell(before);
        var queue = shell.Player.Queue.Select(q => q.Id).ToList();
        var index = shell.Player.Index;
        var remote = shell.Player.Remote is not null;
        var asked = hub.Registers;

        await Send(() => shell.PlayOn.TakeOver(new TakeOverDto(null!, null!, true)));

        Assert.Equal(queue, shell.Player.Queue.Select(q => q.Id));
        Assert.Equal(index, shell.Player.Index);
        Assert.Equal(remote, shell.Player.Remote is not null);
        Assert.Equal(asked + 1, hub.Registers);
    }

    [AvaloniaFact]
    public async Task A_bad_answer_to_that_question_does_not_ask_again()
    {
        var (shell, hub) = await Shell("mirroring");
        var asked = hub.Registers;
        hub.Snapshot = new PlaybackSnapshotDto(null!, null!, null!);
        await Send(() => shell.PlayOn.StateChanged(null!));
        await Pump();
        Assert.Equal(asked + 1, hub.Registers);
    }

    [AvaloniaFact]
    public async Task The_chosen_copy_of_a_track_plays()
    {
        var (shell, _) = await Shell("playing");
        await Send(() => shell.PlayOn.ExecuteCommand(new PlaybackCommandDto(PlaybackCommandKind.PlayTracks, TrackIds: [A.Id, B.Id, A.Id], StartIndex: 2, Tracks: [A, B, A])));
        Assert.Equal(2, shell.Player.Index);
        Assert.Equal(A.Id, shell.Player.Current!.Track.Id);
    }

    [AvaloniaFact]
    public async Task An_entry_with_an_id_that_is_there_twice_keeps_its_own_place()
    {
        var (shell, _) = await Shell("idle");
        var queue = new PlaybackQueueDto(9, [Item(First, A), Item(First, B), Item(Second, A)]);
        await Send(() => shell.PlayOn.TakeOver(new TakeOverDto(State(Here), queue, true)));
        Assert.Equal(0, shell.Player.Index);
        shell.Player.Next();
        var second = shell.Player.Current!;
        Assert.Equal(B.Id, second.Track.Id);
        // An edit finds the playing entry by its id: it must not jump to the first one.
        shell.Player.MoveItem(Second, null);
        Assert.Equal(second.Id, shell.Player.Current!.Id);
        Assert.Equal(B.Id, shell.Player.Current!.Track.Id);

        Assert.Equal(HubMessages.Read(queue).Items.Select(i => i.ItemId), HubMessages.Read(queue).Items.Select(i => i.ItemId));
    }

    /// <summary>The device that plays knows only the id both entries came with, never the one made up here.</summary>
    [AvaloniaFact]
    public async Task A_command_about_a_made_up_id_is_not_sent()
    {
        var (shell, hub) = await Shell("idle");
        var third = Guid.NewGuid();
        await Send(() =>
        {
            shell.PlayOn.QueueChanged(new PlaybackQueueDto(9, [Item(First, A), Item(First, B), Item(Second, A), Item(third, B)]));
            shell.PlayOn.StateChanged(State(There));
        });
        var player = shell.Player;
        var copy = player.Queue[1].Id;
        Assert.NotEqual(First, copy);

        player.Move(3, 2); // behind the copy: the web player would put it on top
        player.Move(1, 3);
        player.Jump(1);
        player.Remove(copy);
        await Pump();
        Assert.Empty(hub.Commands);

        player.Remove(new[] { copy, third });
        player.Move(3, 1); // behind the first entry, which the other device knows
        await Pump();
        Assert.Equal([PlaybackCommandKind.Remove, PlaybackCommandKind.Move], hub.Commands.Select(c => c.Kind));
        Assert.Equal([third], hub.Commands[0].ItemIds!);
        Assert.Equal((third, First), (hub.Commands[1].ItemId, hub.Commands[1].AfterItemId));
    }

    /// <summary>A shell on a hub in memory.</summary>
    private sealed record Connected(ShellViewModel Shell, FakeHub Hub);

    private static async Task<Connected> Shell(string before)
    {
        var ui = await ViewShell.Create();
        var hub = new FakeHub();
        await ui.Shell.PlayOn.Connect(hub, Here);
        if (before != "idle")
        {
            var queue = new PlaybackQueueDto(3, [Item(First, A), Item(Second, B)]);
            await Send(() =>
            {
                if (before == "playing") ui.Shell.PlayOn.TakeOver(new TakeOverDto(State(Here, revision: 3), queue, true));
                else
                {
                    ui.Shell.PlayOn.QueueChanged(queue);
                    ui.Shell.PlayOn.StateChanged(State(There, revision: 3));
                }
            });
            Assert.Equal(2, ui.Shell.Player.Queue.Count);
            hub.Snapshot = new PlaybackSnapshotDto([], State(before == "playing" ? Here : There, revision: 3), queue);
        }
        return new Connected(ui.Shell, hub);
    }

    private static async Task Send(Action message)
    {
        await Task.Run(message);
        await Pump();
    }

    private static async Task Pump()
    {
        for (var i = 0; i < 2; i++)
        {
            Dispatcher.UIThread.RunJobs();
            await Task.Delay(1);
        }
    }
}
