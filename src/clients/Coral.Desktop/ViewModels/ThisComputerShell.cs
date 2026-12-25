using System.Net;
using Avalonia.Threading;
using Coral.Desktop.Api;
using Coral.Desktop.Services;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// "Use this computer": the library on this computer, served by Coral's built-in server in this process, or by a Coral
/// server that already runs on the same data folder. Everything here runs on the UI thread.
/// </summary>
public sealed partial class ShellViewModel
{
    /// <summary>The library on this computer; null where the app can't host it (tests that don't need it).</summary>
    public ThisComputer? Local { get; }

    /// <summary>The system's folder picker (set by the main window); null when there is none.</summary>
    public Func<Task<string?>>? PickFolder { get; set; }

    /// <summary>
    /// The file an earlier build kept the owner's tokens in. Nothing is stored for the library on this computer now:
    /// the owner signs in again with each connection.
    /// </summary>
    internal const string OldSessionFile = "this-computer.json";

    /// <summary>
    /// A stand-in for CoralApi's token: the library's handler sets the connection's own token on every request.
    /// </summary>
    private const string HandlerSetsTheToken = "set-by-the-handler";

    /// <summary>
    /// First start's "Use this computer" (and Try again): starts the library on this computer, signs in as its owner,
    /// opens Home, and asks for a music folder when the library has none. A problem shows on the first start's page.
    /// </summary>
    internal async Task UseThisComputer()
    {
        if (Local is null) return;
        var welcome = Welcome ??= new WelcomeViewModel(this);
        welcome.Problem = LocalProblem.None;
        welcome.Starting = true;
        await Guard.Run(async () =>
        {
            var start = await Local.Start();
            if (Welcome != welcome) return;
            if (!start.Ok)
            {
                welcome.Problem = start.Problem;
                return;
            }
            if (await SignInThisComputer(start.Connection!) is not { } login)
            {
                if (Welcome == welcome) welcome.Problem = LocalProblem.StartFailed;
                return;
            }
            if (Welcome != welcome) return;
            if (Api is not null) Close();
            OpenThisComputer(login.User.Username, login.DeviceId);
            Connected(start.Connection!);
            Welcome = null;
            await AskForMusicIfEmpty();
        }, "use this computer", _ => welcome.Problem = LocalProblem.StartFailed);
        welcome.Starting = false;
    }

    /// <summary>
    /// Signs in as the owner on <paramref name="connection"/> (the API's local sign-in) and keeps this device's id with
    /// the preferences. Null when it fails; a running server that refuses local sign-in opens its sign-in page.
    /// </summary>
    private async Task<LoginResponse?> SignInThisComputer(LocalConnection connection)
    {
        try
        {
            var login = await Local!.SignIn();
            if (Prefs.ThisComputerDevice != login.DeviceId || Prefs.ThisComputerOwner != login.User.Username
                || Prefs.Library != LibraryChoice.ThisComputer)
                SavePrefs(Prefs with
                {
                    ThisComputerDevice = login.DeviceId, ThisComputerOwner = login.User.Username, Library = LibraryChoice.ThisComputer,
                });
            return login;
        }
        catch (CoralApiException e) when (e.Status == HttpStatusCode.Forbidden && connection is RunningConnection running)
        {
            // That server turned local sign-in off: its own sign-in page, with its address.
            Console.Error.WriteLine($"[Coral] the Coral server on this computer refused local sign-in: {e.Message}");
            if (Api is not null) Close();
            Welcome = null;
            SignIn.Server = running.Address.Authority;
            SignIn.RefusedLocal();
            return null;
        }
        catch (Exception e) when (e is CoralApiException or InvalidOperationException or HttpRequestException)
        {
            Console.Error.WriteLine($"[Coral] couldn't sign in to the library on this computer: {e}");
            return null;
        }
    }

    /// <summary>
    /// The library on this computer. Requests wait in the handler for the server, and carry the token of the connection
    /// they go to; nothing is saved but the device id.
    /// </summary>
    internal void OpenThisComputer(string username, Guid deviceId)
    {
        if (Local is not { } local) return;
        Username = username;
        UsesThisComputer = true;
        Player.ThisComputer = local;
        var api = new CoralApi(ThisComputer.Base, new Tokens(HandlerSetsTheToken, null), onTokens: _ => { },
            // The handler signs in again on a 401; one that still gets through means local sign-in itself fails.
            onSignedOut: () => Console.Error.WriteLine("[Coral] the library on this computer refused the owner's sign-in"),
            handler: local.Handler);
        Opened(api, new Coral.Desktop.Playback.SignalRPlaybackHub(ThisComputer.Base, api.HubToken, local),
            new Coral.Desktop.Playback.SignalRLibraryHub(ThisComputer.Base, api.HubToken, local), deviceId);
        WatchMissingFolders(++_folderWatch).Forget();
    }

    /// <summary>A later start: the window is open on Home; a start that fails covers it with its problem.</summary>
    private async Task ConnectThisComputer()
    {
        if (Local is null) return;
        var start = await Local.Start();
        if (!UsesThisComputer) return;
        if (!start.Ok)
        {
            Welcome = new WelcomeViewModel(this) { Problem = start.Problem };
            return;
        }
        Connected(start.Connection!);
        // The owner's name for the sidebar; the pages' requests share this sign-in.
        if (await SignInThisComputer(start.Connection!) is { } login) Username = login.User.Username;
        else if (UsesThisComputer && Api is not null) Welcome = new WelcomeViewModel(this) { Problem = LocalProblem.StartFailed };
    }

    private void Connected(LocalConnection connection)
    {
        OnThisComputer = connection is EmbeddedConnection;
        OnPropertyChanged(nameof(OfflineTitle));
    }

    /// <summary>
    /// The library on this computer stopped answering (the Coral server on its data folder stopped): start again,
    /// which connects to a server that has the folder, or else starts the built-in one.
    /// </summary>
    private async Task<bool> ReconnectThisComputer()
    {
        // A problem covers the window ("Coral is already open", "Coral can’t start"): only its Try again starts again,
        // so the offline watch neither retries the start in the background nor leaves the cover over a working library.
        if (Local is null || Welcome is { Problem: not LocalProblem.None }) return false;
        var start = await Local.Start();
        if (!start.Ok || !UsesThisComputer) return false;
        Connected(start.Connection!);
        return true;
    }

    /// <summary>An empty library: the system's folder picker; the picked folder is added and scans.</summary>
    private async Task AskForMusicIfEmpty()
    {
        if (Api is not { } api) return;
        try
        {
            if ((await api.MusicFolders()).Count > 0) return;
        }
        catch (CoralApiException e)
        {
            Failed(e);
            return;
        }
        await PickAndAddFolder();
    }

    /// <summary>Home's "Add a music folder" and the first start: pick a folder, add it, and Home follows its scan.</summary>
    internal Task PickAndAddFolder() => Guarded(async () =>
    {
        if (PickFolder is null || await PickFolder() is not { } path) return;
        await AddFolderOnThisComputer(path);
    });

    internal async Task AddFolderOnThisComputer(string path)
    {
        if (Api is not { } api) return;
        await Guarded(async () =>
        {
            var folder = await api.AddMusicFolder(path);
            // The scan waits for the GPU answer; it starts once the offer closes.
            if (folder is { GpuOffer: { } offer })
                OpenGpuOffer(offer.DownloadBytes, GpuOfferStart.Offer, ReloadHome);
            ReloadHome();
        });
    }

    private void ReloadHome()
    {
        if (CurrentPage is HomePageViewModel home) home.Reload().Forget();
    }

    /// <summary>
    /// Settings › Library: the library on this computer. The choice is saved first, so the next start opens this
    /// computer also when Coral closes before the built-in server is up. Nothing goes to the server (it may be gone):
    /// its session stays saved, for switching back.
    /// </summary>
    internal Task SwitchToThisComputer() => Guarded(async () =>
    {
        if (Local is null || UsesThisComputer) return;
        SavePrefs(Prefs with { Library = LibraryChoice.ThisComputer });
        // The play heard here is reported while the server answers; an unreachable one isn't waited for.
        if (!Offline) await Task.WhenAny(Player.EndPlay(), Task.Delay(TimeSpan.FromSeconds(2)));
        Close();
        Welcome = new WelcomeViewModel(this);
        await UseThisComputer();
    });

    /// <summary>
    /// Settings › Library or the first start's "Connect to a server": the saved server session, else the sign-in page.
    /// The built-in server stops; the library on this computer and its session stay.
    /// </summary>
    internal Task SwitchToServer() => Guarded(async () =>
    {
        if (UsesThisComputer)
        {
            await Task.WhenAny(Player.EndPlay(), Task.Delay(TimeSpan.FromSeconds(2)));
            Close();
        }
        Welcome = null;
        if (Local is { } local) await local.Stop();
        SavePrefs(Prefs with { Library = LibraryChoice.Server });
        if (Api is null && _sessions.Load() is { } saved && CoralApi.Normalize(saved.Server) is { } server)
        {
            SignIn.Server = saved.Server;
            Open(server, saved);
        }
        else if (Api is null)
        {
            if (Prefs.Server is { } last) SignIn.Server = last;
            SignIn.CheckLocal();
        }
    });

    // MARK: Music folders that are gone

    /// <summary>A music folder of the library on this computer is gone: a notice over Home until it is back.</summary>
    public bool HasMissingFolder => MissingFolders.Count > 0;

    public string MissingFolderLine => MissingFolders switch
    {
        [var one] => $"Can’t find the music folder {one}.",
        { Count: var n } => $"Can’t find {n} music folders.",
    };

    private int _folderWatch;

    internal void SetMissingFolders(IEnumerable<string> missing)
    {
        MissingFolders.Clear();
        foreach (var m in missing) MissingFolders.Add(m);
        OnPropertyChanged(nameof(HasMissingFolder));
        OnPropertyChanged(nameof(MissingFolderLine));
    }

    /// <summary>How often the music folders of the library on this computer are checked.</summary>
    internal TimeSpan FolderCheckEvery { get; set; } = TimeSpan.FromSeconds(30);

    private async Task WatchMissingFolders(int watch)
    {
        while (watch == _folderWatch && UsesThisComputer)
        {
            await CheckMissingFolders();
            await Task.Delay(FolderCheckEvery);
        }
    }

    /// <summary>Folders of the library on this computer that aren't on this disk now (a drive unplugged, a folder moved).</summary>
    internal async Task CheckMissingFolders()
    {
        if (!UsesThisComputer || Api is not { } api) return;
        try
        {
            var folders = await api.MusicFolders();
            var missing = (await Task.Run(() => folders.Where(f => !Directory.Exists(f.Path)).Select(f => f.Path).ToList()));
            if (Api != api || missing.SequenceEqual(MissingFolders)) return;
            SetMissingFolders(missing);
            if (missing.Count > 0) Console.Error.WriteLine($"[Coral] music folders not found: {string.Join(", ", missing)}");
        }
        catch (Exception e)
        {
            // Every 30 seconds: the whole error only when it isn't the server's.
            Console.Error.WriteLine($"[Coral] music folders: {(e is CoralApiException ? e.Message : e)}");
        }
    }
}
