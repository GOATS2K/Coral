using Coral.Desktop.Api;
using Coral.Desktop.Services;
using Coral.Desktop.ViewModels;
using Microsoft.Extensions.DependencyInjection;

namespace Coral.Desktop.EmbeddedTests;

/// <summary>
/// The owner's sign-in on the library on this computer: tokens live in memory with one connection, the device is
/// reused, a 401 signs in once, and the built-in server opens the library with local sign-in off.
/// </summary>
[Collection(nameof(OnThisComputer))]
public class TokenTests(FirstStart first)
{
    [Fact]
    public async Task NoTokenIsSavedAndTwoStartsKeepOneDeviceAndOneSession()
    {
        var tokens = new List<string>(first.Tokens);
        var devices = new List<Guid>();
        IReadOnlyList<DeviceDto> before = [];
        for (var i = 0; i < 2; i++)
        {
            var app = AppShell.Create();
            try
            {
                await app.Shell.Start();
                Assert.True(app.Shell.IsSignedIn);
                var login = await app.Local.SignIn();
                tokens.Add(login.AccessToken!);
                if (login.RefreshToken is { } refresh) tokens.Add(refresh);
                devices.Add(login.DeviceId);
                var now = await app.Shell.Api!.Devices();
                if (i == 0) before = now;
                else Assert.Equal(before.Count, now.Count);
                Assert.Single(now, d => d.Id == login.DeviceId);
                Assert.True(now.Single(d => d.Id == login.DeviceId).HasActiveSession);
            }
            finally
            {
                await app.Close();
            }
        }
        // One device for the first start and both later starts.
        Assert.Single(devices.Distinct());
        Assert.Equal(devices[0], new PreferencesStore(AppShell.AppData).Load().ThisComputerDevice);
        // Nothing in the app's data folder holds a token.
        Assert.Empty(AppShell.FilesHolding(tokens));
        Assert.False(File.Exists(Path.Combine(AppShell.AppData, ShellViewModel.OldSessionFile)));
    }

    [Fact]
    public async Task A401SignsInOnceForEveryWaitingRequest()
    {
        await using var local = Library.NewLocal();
        var start = await local.Start();
        var embedded = Assert.IsType<EmbeddedConnection>(start.Connection);
        var api = Library.Api(local);
        await api.Me();
        var signIns = local.SignIns;

        // Another sign-in of this device (as from another app run) replaces its session: the handler's token is stale.
        await CoralApi.LocalLogin(embedded.Coral.BaseAddress, local.DeviceId, embedded.Coral.Handler);
        var answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => api.Me()));
        Assert.All(answers, me => Assert.Equal(first.Owner.Id, me.Id));
        Assert.Equal(signIns + 1, local.SignIns);
    }

    [Fact]
    public async Task LocalSignInOffStillOpensTheLibraryOnTheBuiltInServer()
    {
        await using var local = Library.NewLocal(services: s =>
            s.PostConfigure<Coral.Configuration.Models.ServerConfiguration>(c => c.Auth.LocalNetworkSignIn = false));
        Assert.True((await local.Start()).Ok);
        var api = Library.Api(local);
        // The API refuses local sign-in here, so the owner signs in in-process.
        var status = await CoralApi.Status(((EmbeddedConnection)local.Current!).Coral.BaseAddress, ((EmbeddedConnection)local.Current!).Coral.Handler);
        Assert.False(status.LocalSignInAvailable);
        Assert.Equal(first.Owner.Id, (await api.Me()).Id);
        Assert.Equal(first.Albums.Count, (await api.AllAlbums()).Count);
    }
}
