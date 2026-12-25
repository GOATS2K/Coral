using Xunit;

namespace Coral.Api.Tests;

public class LibraryHubAdminsTests
{
    private readonly LibraryHubAdmins _admins = new();
    private readonly Guid _user = Guid.NewGuid();

    [Fact]
    public async Task OnlyOpenAdminConnections_AreListed()
    {
        await _admins.Connected("admin", _user, () => Task.FromResult(true));
        await _admins.Connected("user", Guid.NewGuid(), () => Task.FromResult(false));
        Assert.Equal(["admin"], _admins.ConnectionIds);

        _admins.Disconnected("admin");
        Assert.Empty(_admins.ConnectionIds);
    }

    [Fact]
    public async Task ARoleChangeWhileTheRoleIsRead_Wins()
    {
        var role = new TaskCompletionSource<bool>();
        var connecting = _admins.Connected("a", _user, () => role.Task);
        Assert.Empty(_admins.ConnectionIds);

        _admins.RoleChanged(_user, false);
        role.SetResult(true);
        await connecting;

        Assert.Empty(_admins.ConnectionIds);
    }
}
