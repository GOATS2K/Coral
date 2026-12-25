using System.Security.Claims;
using Coral.Api.Controllers;
using Coral.Api.RemoteControl;
using Coral.Dto.Auth;
using Coral.Dto.RemoteControl;
using Coral.Services.RemoteControl;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Xunit;

namespace Coral.Api.Tests;

/// <summary>POST api/remote/leave: a page that goes away gives up the player at once.</summary>
public class RemoteControlControllerTests : IAsyncLifetime
{
    private static readonly Guid User = Guid.NewGuid();
    private static readonly Guid Browser = Guid.NewGuid();
    private static readonly List<KnownPlaybackDevice> Known = [new(Browser, "Chrome on Linux", PlaybackDeviceKind.Web, DateTimeOffset.UnixEpoch)];

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 15, 12, 0, 0, TimeSpan.Zero));
    private readonly IHubContext<PlaybackHub> _hub = Substitute.For<IHubContext<PlaybackHub>>();
    private readonly PlaybackCoordinator _coordinator;

    public RemoteControlControllerTests()
    {
        _coordinator = new PlaybackCoordinator(_hub, Substitute.For<IServiceScopeFactory>(),
            NullLogger<PlaybackCoordinator>.Instance, _time, new Coral.Services.RemoteControl.PlayingTracks());
    }

    public Task InitializeAsync() => _coordinator.StartAsync(CancellationToken.None);
    public Task DisposeAsync() => _coordinator.StopAsync(CancellationToken.None);

    private RemoteControlController Controller(Guid deviceId) => new(_coordinator)
    {
        ControllerContext = new ControllerContext
        {
            HttpContext = new DefaultHttpContext
            {
                User = new ClaimsPrincipal(new ClaimsIdentity(
                [
                    new Claim(ClaimTypes.NameIdentifier, User.ToString()),
                    new Claim(AuthConstants.ClaimTypes.DeviceId, deviceId.ToString()),
                ], "test")),
            },
        },
    };

    private Task<PlaybackSnapshotDto?> Snapshot() => _coordinator.Run((now, s) => s.Snapshot(User, now), _ => []);

    private async Task BrowserPlaying()
    {
        await _coordinator.Run((now, s) => s.Register(User, Browser, "tab", true, true, Known, now), r => r.Messages);
        var report = new PlaybackStateReportDto(null, null, true, 0, false, null, RepeatMode.Off, false, 0.5, null);
        await _coordinator.Run((now, s) => s.ReportState(User, Browser, report, null, now));
    }

    [Fact]
    public async Task Leave_ThePlayersOnlyTab_EndsPlaybackAtOnce()
    {
        await BrowserPlaying();

        Assert.IsType<NoContentResult>(await Controller(Browser).Leave(new LeaveRequestDto("tab")));

        var snapshot = await Snapshot();
        Assert.Null(snapshot!.State.ActiveDeviceId);
        Assert.False(snapshot.Devices.Single().IsOnline);
        var group = _hub.Clients.Received().Group(PlaybackCoordinator.UserGroup(User));
        await group.Received().SendCoreAsync(PlaybackHubMethods.StateChanged,
            Arg.Is<object?[]>(a => ((PlaybackStateDto)a[0]!).ActiveDeviceId == null), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Leave_FromAnotherDevice_DoesNotTouchThePlayer()
    {
        await BrowserPlaying();

        // The connection id is the player's, but the sign-in is another device's
        Assert.IsType<NoContentResult>(await Controller(Guid.NewGuid()).Leave(new LeaveRequestDto("tab")));

        var snapshot = await Snapshot();
        Assert.Equal(Browser, snapshot!.State.ActiveDeviceId);
        Assert.True(snapshot.Devices.Single().IsOnline);
    }
}
