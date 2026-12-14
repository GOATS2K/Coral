using System.Buffers;
using System.Text;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Microsoft.AspNetCore.SignalR;
using Microsoft.AspNetCore.SignalR.Protocol;
using Microsoft.Extensions.Options;

namespace Coral.Desktop.Tests;

/// <summary>
/// #124: whole hub frames, read by SignalR's JSON protocol set up as the app's hub, with a context kind this app doesn't
/// know (a newer server's). The kind reads as Other and the rest of the message still arrives (as iOS, #121).
/// </summary>
public class HubContextKindTests
{
    private const string Seed = "5b0e6e9e-4d0a-4b8e-9d55-0d2f1d4b7c11";
    private const string Item = "0f9a3c1e-2b7d-4e55-8a61-3c2d1b0a9f88";
    private const string Device = "7c4f2a10-9e3b-4d6c-b1a2-5e8f0d7c6b33";

    private const string State = $$$"""
        {"revision":7,"activeDeviceId":"{{{Device}}}","queueRevision":3,"currentItemId":"{{{Item}}}","interlude":null,
         "isPlaying":true,"positionMs":30000,"updatedAt":"2026-12-14T10:00:00+00:00","serverTime":"2026-12-14T10:00:01+00:00",
         "shuffle":false,"unshuffledOrder":null,"repeat":"All","autoplay":true,"volume":0.5,
         "context":{"kind":"Radio","id":"{{{Seed}}}","name":null}}
        """;

    private const string Queue = $$$"""{"queueRevision":3,"items":[{"itemId":"{{{Item}}}","trackId":"{{{Seed}}}","auto":false,"playlistId":null,"track":null}]}""";

    private sealed class Binder : IInvocationBinder
    {
        public IReadOnlyList<Type> GetParameterTypes(string methodName) => methodName switch
        {
            "StateChanged" => [typeof(PlaybackStateDto)],
            "ExecuteCommand" => [typeof(PlaybackCommandDto)],
            "TakeOver" => [typeof(TakeOverDto)],
            _ => throw new ArgumentException(methodName),
        };

        public Type GetReturnType(string invocationId) => typeof(PlaybackSnapshotDto);
        public Type GetStreamItemType(string streamId) => throw new NotSupportedException();
    }

    private static HubMessage Read(string frame)
    {
        var options = new JsonHubProtocolOptions();
        SignalRPlaybackHub.Json(options);
        var protocol = new JsonHubProtocol(Options.Create(options));
        var input = new ReadOnlySequence<byte>(Encoding.UTF8.GetBytes(frame + "\u001e"));
        Assert.True(protocol.TryParseMessage(ref input, new Binder(), out var message));
        return message!;
    }

    /// <summary>A failed argument read comes back as InvocationBindingFailureMessage: the message would be dropped.</summary>
    private static T Argument<T>(string target, string argument)
    {
        var message = Read($$$"""{"type":1,"target":"{{{target}}}","arguments":[{{{argument}}}]}""");
        var invocation = Assert.IsType<InvocationMessage>(message);
        return Assert.IsType<T>(invocation.Arguments.Single());
    }

    private static void AssertState(PlaybackStateDto state)
    {
        Assert.Equal(new PlaybackContextDto(HubContextKind.Other, Guid.Parse(Seed)), state.Context);
        Assert.Equal(7, state.Revision);
        Assert.Equal(Guid.Parse(Device), state.ActiveDeviceId);
        Assert.Equal(Guid.Parse(Item), state.CurrentItemId);
        Assert.True(state.IsPlaying);
        Assert.Equal(30000, state.PositionMs);
        Assert.Equal(HubRepeatMode.All, state.Repeat);
        Assert.True(state.Autoplay);
        Assert.Equal(0.5, state.Volume);
    }

    [Fact]
    public void StateChangedWithAnUnknownKindStillReads()
    {
        var state = Argument<PlaybackStateDto>("StateChanged", State);
        AssertState(state);
        // A nameless Other has no page here: no "Playing from", as before.
        Assert.Null(Player.FromHub(state.Context));
    }

    [Fact]
    public void ExecuteCommandWithAnUnknownKindStillReads()
    {
        var command = Argument<PlaybackCommandDto>("ExecuteCommand",
            $$$"""{"kind":"PlayTracks","trackIds":["{{{Seed}}}"],"startIndex":0,"context":{"kind":"Radio","id":"{{{Seed}}}"}}""");
        Assert.Equal(PlaybackCommandKind.PlayTracks, command.Kind);
        Assert.Equal([Guid.Parse(Seed)], command.TrackIds!);
        Assert.Equal(0, command.StartIndex);
        Assert.Equal(HubContextKind.Other, command.Context!.Kind);
    }

    [Fact]
    public void TakeOverWithAnUnknownKindStillReads()
    {
        var takeOver = Argument<TakeOverDto>("TakeOver", $$$"""{"state":{{{State}}},"queue":{{{Queue}}},"play":true,"transferId":"{{{Device}}}"}""");
        AssertState(takeOver.State);
        Assert.Single(takeOver.Queue.Items);
        Assert.True(takeOver.Play);
    }

    [Fact]
    public void TheRegisterSnapshotWithAnUnknownKindStillReads()
    {
        var message = Read($$$"""{"type":3,"invocationId":"1","result":{"devices":[],"state":{{{State}}},"queue":{{{Queue}}}}}""");
        var completion = Assert.IsType<CompletionMessage>(message);
        Assert.Null(completion.Error);
        var snapshot = Assert.IsType<PlaybackSnapshotDto>(completion.Result);
        AssertState(snapshot.State);
        Assert.Equal(3, snapshot.Queue.QueueRevision);
    }

    [Fact]
    public void WhatThisAppSendsIsUnchanged()
    {
        var options = new JsonHubProtocolOptions();
        SignalRPlaybackHub.Json(options);
        var json = System.Text.Json.JsonSerializer.Serialize(new PlaybackContextDto(HubContextKind.Favorites), options.PayloadSerializerOptions);
        Assert.Equal("""{"kind":"Favorites","id":null,"name":null}""", json);
    }
}
