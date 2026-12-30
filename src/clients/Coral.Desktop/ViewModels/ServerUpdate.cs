using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>The bubble on the user's initial circle for an update of the server on another machine.</summary>
public sealed partial class ShellViewModel
{
    /// <summary>The server's last answer named a release newer than itself.</summary>
    private bool _serverIsOld;

    partial void OnIsAdminChanged(bool value) => ShowServerUpdate();

    /// <summary>Only admins can update the server. The built-in server has this app's update.</summary>
    private void ShowServerUpdate() => Updates.ServerHasUpdate = _serverIsOld && IsAdmin && !OnThisComputer;

    /// <summary>Asks after sign-in and every hour, until this library closes.</summary>
    private async Task WatchServerUpdate()
    {
        var api = Api;
        while (api is not null && Api == api)
        {
            await CheckServerUpdate();
            await Task.Delay(TimeSpan.FromHours(1), Player.Time);
        }
    }

    internal async Task CheckServerUpdate()
    {
        if (Api is not { } api) return;
        try
        {
            ServerVersionRead(api, await api.ServerVersion());
        }
        catch (Exception e)
        {
            Guard.Log("server version", e);
            ServerVersionRead(api, null);
        }
    }

    /// <summary>What a server said, or null when it can't be read. An answer from a library that closed changes nothing.</summary>
    internal void ServerVersionRead(ICoralApi api, ServerVersionDto? version)
    {
        if (Api != api) return;
        _serverIsOld = version is not null && SettingsPageViewModel.UpdateVersion(version) is not null;
        ShowServerUpdate();
    }
}
