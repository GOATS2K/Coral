using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Configuration;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>A playlist in the sidebar (44px row, 32px 2×2 mosaic).</summary>
public sealed partial class SidebarPlaylist(PlaylistSummaryDto playlist, IReadOnlyList<Uri> mosaic) : ObservableObject, IInPlace<SidebarPlaylist>
{
    /// <summary>Its page is open: the row is lit, as Favourites and Recently played are on theirs.</summary>
    [ObservableProperty] private bool _isActive;
    /// <summary>Dragged tracks are over it: letting go adds them.</summary>
    [ObservableProperty] private bool _isDropTarget;
    public PlaylistSummaryDto Playlist { get; private set; } = playlist;
    public string Name => Playlist.Name;
    public IReadOnlyList<Uri> Mosaic { get; private set; } = mosaic;
    /// <summary>Offline: greyed when none of it is on disk.</summary>
    public MenuTarget Target => new PlaylistTarget(Playlist.Id, Playlist.Name);

    public bool Become(SidebarPlaylist next)
    {
        Playlist = next.Playlist;
        Mosaic = InPlace.Covers(Mosaic, next.Mosaic)!;
        OnPropertyChanged(string.Empty);
        return true;
    }
}

/// <summary>
/// The main window: session, sidebar, navigation (back/forward history), the player and the Now playing panel.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly SessionStore _sessions;
    private readonly PreferencesStore? _preferences;

    /// <summary>Server address, appearance and streaming quality; saved apart from the session.</summary>
    public Preferences Prefs { get; private set; }

    /// <summary>Settings › Key and BPM: the Key and BPM columns and the key notation every track row binds to.</summary>
    public TrackColumns TrackInfo { get; }

    /// <summary>Settings › Updates and the bubble on the user's initial circle.</summary>
    public UpdatesViewModel Updates { get; } = new() { Current = BuildInfo.Of(typeof(ShellViewModel).Assembly).Version };

    /// <summary>
    /// Home's "Not played yet" order: picked once per app run, so the row stays the same when the user comes back to
    /// Home and changes on the next start.
    /// </summary>
    public int SampleSeed { get; internal set; } = Random.Shared.Next();

    public void SavePrefs(Preferences prefs)
    {
        Prefs = prefs;
        _preferences?.Save(prefs);
    }
    private int _volumeVersion;

    /// <summary>How long the volume must stay the same before it is saved, so a drag saves once.</summary>
    public static readonly TimeSpan VolumeSaveDelay = TimeSpan.FromMilliseconds(400);

    private void SaveVolume(double volume) => SaveVolumeLater(volume).Forget();

    private async Task SaveVolumeLater(double volume)
    {
        var version = ++_volumeVersion;
        await Task.Delay(VolumeSaveDelay, Player.Time);
        if (version == _volumeVersion && Prefs.Volume != volume) SavePrefs(Prefs with { Volume = volume });
    }

    private readonly List<PageViewModel> _history = [];
    private int _at = -1;

    /// <summary>Where GET answers are cached for offline browsing; null keeps no cache (tests).</summary>
    private readonly string? _cacheRoot;

    public ShellViewModel(Player player, SessionStore sessions, Lighting? lighting, PreferencesStore? preferences = null,
        DownloadStore? downloads = null, string? cacheRoot = null, ThisComputer? thisComputer = null)
    {
        Player = player;
        _sessions = sessions;
        Local = thisComputer;
        // An earlier build kept the owner's tokens in a file: nothing is stored for this computer now.
        try { File.Delete(Path.Combine(sessions.Folder, OldSessionFile)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Console.Error.WriteLine($"[Coral] {OldSessionFile}: {e.Message}"); }
        _preferences = preferences;
        _cacheRoot = cacheRoot;
        Prefs = preferences?.Load() ?? new Preferences();
        // This device on the library on this computer: every sign-in sends it, so the server reuses the device.
        if (Local is not null) Local.DeviceId ??= Prefs.ThisComputerDevice;
        Player.Bitrate = Prefs.Bitrate;
        // Key and BPM: kept on this computer with the other display settings; a change is saved at once.
        TrackInfo = new TrackColumns(Prefs.ShowKey, Prefs.ShowBpm, Prefs.KeyNotation);
        TrackInfo.PropertyChanged += (_, _) =>
        {
            if (Prefs.ShowKey != TrackInfo.ShowKey || Prefs.ShowBpm != TrackInfo.ShowBpm || Prefs.KeyNotation != TrackInfo.Notation)
                SavePrefs(Prefs with { ShowKey = TrackInfo.ShowKey, ShowBpm = TrackInfo.ShowBpm, KeyNotation = TrackInfo.Notation });
        };
        // The saved volume, else full; a change here is saved once the slider rests.
        Player.Volume = Prefs.Volume ?? 100;
        Player.VolumeSet = SaveVolume;
        // No download store given (tests): one beside the session, so it goes wherever the session's folder goes.
        var scratch = Path.Combine(sessions.Folder, "downloads");
        Downloads = downloads ?? new DownloadStore(() => Api, scratch, scratch);
        Player.LocalFile = Downloads.Local;
        Player.FindFile = Downloads.FindFile;
        RecentSearches = new RecentSearches(this);
        DownloadMarks.Blocked = ShowNotDownloaded;
        // A filtered screen picks up music as it lands on (or leaves) this computer.
        var local = -1;
        Downloads.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName != nameof(DownloadStore.Version)) return;
            var now = Downloads.LocalTracks().Count;
            if (now == local) return;
            local = now;
            if (CurrentPage is { DownloadedOnly: true } page) page.Resort();
        };
        Player.IsOffline = () => Offline;
        Lighting = lighting;
        PlayOn = new Coral.Desktop.Playback.RemoteControl(player) { Notify = ShowBanner, DismissBanner = DismissBanner };
        NowPlaying = new NowPlayingViewModel(this);
        SignIn = new SignInViewModel(this);
        Player.QueueChanged += (_, _) => OnPlayerChanged();
        Player.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Player.Paused)) DismissWhenMusicPlays();
        };
        MixesChanged += () => LoadPlayingMix().Forget();
    }

    public Player Player { get; }

    /// <summary>Play on: this computer and the user's other devices, through the server's playback hub.</summary>
    public Coral.Desktop.Playback.RemoteControl PlayOn { get; }
    public Lighting? Lighting { get; }
    /// <summary>Downloads.</summary>
    public DownloadStore Downloads { get; }

    /// <summary>
    /// Downloads exist only for a server on another computer; a server on this one already has the music on this
    /// disk. Downloads made while the server counted as remote stay on disk, hidden.
    /// </summary>
    public bool HasDownloads => Api is not null && !_serverIsLocal;
    private bool _serverIsLocal;

    partial void OnApiChanged(ICoralApi? value)
    {
        _serverIsLocal = value is not null && Services.LocalServer.IsLocal(value.Base);
        OnPropertyChanged(nameof(HasDownloads));
        if (value is null || _serverIsLocal) return;
        // A host name (a LAN or MagicDNS name) may still point back at this computer.
        Task.Run(async () =>
        {
            if (!await Services.LocalServer.IsLocalAsync(value.Base)) return;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (Api != value) return;
                _serverIsLocal = true;
                OnPropertyChanged(nameof(HasDownloads));
                CurrentPage?.Resort();
            });
        }).Forget();
    }
    public NowPlayingViewModel NowPlaying { get; }
    public SignInViewModel SignIn { get; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsSignedIn), nameof(ShowsSignIn))] private ICoralApi? _api;
    public bool IsSignedIn => Api is not null;

    /// <summary>Setting up a new server: its two steps cover the window (step 2 is already signed in).</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowsSignIn), nameof(IsSettingUp))] private SetupViewModel? _setup;
    public bool IsSettingUp => Setup is not null;
    partial void OnSetupChanged(SetupViewModel? oldValue, SetupViewModel? newValue) => oldValue?.Music?.Close();
    /// <summary>First start: "Use this computer" or "Connect to a server" covers the window.</summary>
    [ObservableProperty] [NotifyPropertyChangedFor(nameof(ShowsSignIn), nameof(ShowsWelcome))] private WelcomeViewModel? _welcome;
    public bool ShowsWelcome => Welcome is not null;

    /// <summary>The sign-in page: signed out, not choosing where the music is, and not setting up a server.</summary>
    public bool ShowsSignIn => !IsSignedIn && Setup is null && Welcome is null;

    /// <summary>
    /// The library is on this computer, in Coral's built-in server (in this process, with no network port): no
    /// Play on, no Sessions, no Sign out.
    /// </summary>
    [ObservableProperty] private bool _onThisComputer;

    /// <summary>"Use this computer" picked, wherever its server runs (built in, or a Coral server on the same data folder).</summary>
    [ObservableProperty] private bool _usesThisComputer;

    /// <summary>Music folders of the library on this computer that can't be found (a drive unplugged, a folder moved).</summary>
    public ObservableCollection<string> MissingFolders { get; } = [];

    [ObservableProperty] private string _username = "";
    public string Initial => Username.Length > 0 ? Username[..1].ToUpperInvariant() : "";

    partial void OnUsernameChanged(string value) => OnPropertyChanged(nameof(Initial));

    internal static string Hash(string s) =>
        Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(s)))[..16];

    // MARK: Session

    /// <summary>Restores the saved session; in dev builds, CORAL_DEV_SERVER/USER/PASSWORD sign in without the form.</summary>
    public async Task Start()
    {
        // An earlier version saved no owner for the downloads: written down before anything can end this session.
        var saved = _sessions.Load();
        if (saved is not null) await Downloads.Restored(saved.Username);
        // The library on this computer: Home opens at once, and its requests wait for the server.
        if (Local is not null && Prefs.Library == LibraryChoice.ThisComputer)
        {
            if (Prefs.ThisComputerDevice is { } device && Prefs.ThisComputerOwner is { Length: > 0 } name)
            {
                OpenThisComputer(name, device);
                await ConnectThisComputer();
            }
            else
            {
                Welcome = new WelcomeViewModel(this);
                await UseThisComputer();
            }
            return;
        }
        if (saved is not null && CoralApi.Normalize(saved.Server) is { } server)
        {
            SignIn.Server = saved.Server;
            Open(server, saved);
            return;
        }
        // Signed out before: the sign-in form keeps the server, and nothing signs in on its own.
        if (Prefs.Server is { } last) SignIn.Server = last;
        // First start: where the music is.
        else if (Local is not null && Prefs.Library is null) Welcome = new WelcomeViewModel(this);
#if DEBUG
        if (Environment.GetEnvironmentVariable("CORAL_DEV_SERVER") is { Length: > 0 } dev)
        {
            SignIn.Server = dev;
            SignIn.Username = Environment.GetEnvironmentVariable("CORAL_DEV_USER") ?? "";
            SignIn.Password = Environment.GetEnvironmentVariable("CORAL_DEV_PASSWORD") ?? "";
            await SignIn.SubmitCommand.ExecuteAsync(null);
        }
#endif
        await Task.CompletedTask;
    }

    /// <param name="stillOpen">Whether the page that signs in is still open: it can close while the last account's downloads
    /// leave the list, and then nothing opens.</param>
    /// <returns>Why this account can't sign in here (the last one's downloads couldn't be removed), or null.</returns>
    internal async Task<string?> SignedIn(Uri server, string typedServer, LoginResponse login, Func<bool>? stillOpen = null)
    {
        // Before the session opens: another account's downloads are gone from the list.
        if (await Downloads.SignedIn(login.User.Id, login.User.Username) is { } problem) return problem;
        if (stillOpen?.Invoke() == false) return null;
        var session = new StoredSession(typedServer, login.User.Username, login.DeviceId, login.AccessToken ?? "", login.RefreshToken);
        _sessions.Save(session);
        SavePrefs(Prefs with { Server = typedServer, Library = LibraryChoice.Server });
        Local?.Stop().Forget();
        Open(server, session);
        return null;
    }

    /// <summary>The server isn't set up: setup's two steps cover the window, step 1 with what was typed on sign-in.</summary>
    internal void StartSetup(Uri server, string typedServer, string username, string password) =>
        Setup = new SetupViewModel(this, server, typedServer) { Username = username, Password = password };

    /// <summary>Setup closes and the sign-in page shows again (Change server, or the server is already set up).</summary>
    internal void LeaveSetup(string username, bool setUpByOthers)
    {
        Setup = null;
        if (setUpByOthers) SignIn.SetUpByOthers(username);
        else
        {
            SignIn.Username = username;
            SignIn.CheckLocal();
        }
    }

    /// <summary>Opens a web page in the user's browser. App sets it.</summary>
    public Action<string> OpenLink { get; set; } = _ => { };

    /// <summary>For tests: the HTTP handler of the signed-in API (null: a real connection).</summary>
    internal HttpMessageHandler? ApiHandler { get; set; }

    private void Open(Uri server, StoredSession session)
    {
        Username = session.Username;
        UsesThisComputer = false;
        OnThisComputer = false;
        Player.ThisComputer = null;
        // A slow answer can come after Sign out, or after the next sign-in: only the open session's answers count.
        CoralApi? api = null;
        void IfOpen(Action act)
        {
            if (api is not null && Api == api) act();
        }
        api = new CoralApi(server, new Tokens(session.AccessToken, session.RefreshToken),
            // On the window's thread: a download can renew the token on another one, and saved there it could come just
            // after Sign out removed the session.
            onTokens: t => OnWindow(() => IfOpen(() =>
            {
                if (!SigningOut) _sessions.Save(session with { AccessToken = t.Access, RefreshToken = t.Refresh });
            })),
            onSignedOut: () => Avalonia.Threading.Dispatcher.UIThread.Post(() => IfOpen(SignOut)), handler: ApiHandler,
            // Per server and user: what one user's library, favourites and history looked like is never shown to another.
            cache: _cacheRoot is null ? null : Path.Combine(_cacheRoot, Hash($"{server}\n{session.Username}")),
            onServedFromCache: () => Avalonia.Threading.Dispatcher.UIThread.Post(() => IfOpen(GoOffline)));
        Opened(api, new SignalRPlaybackHub(server, api.HubToken), new SignalRLibraryHub(server, api.HubToken), session.DeviceId);
    }

    /// <summary>At once on the window's thread, else as soon as it has time.</summary>
    private static void OnWindow(Action act)
    {
        if (Avalonia.Threading.Dispatcher.UIThread.CheckAccess()) act();
        else Avalonia.Threading.Dispatcher.UIThread.Post(act);
    }

    /// <summary>A signed-in API: the hub, the downloads, Home and the sidebar.</summary>
    private void Opened(CoralApi api, IPlaybackHub hub, ILibraryHub library, Guid deviceId)
    {
        Api = api;
        PlayOn.Connect(hub, deviceId).Forget();
        ListenToLibrary(library).Forget();
        Downloads.Resume().Forget();
        _history.Clear();
        _at = -1;
        GoHome();
        ResumeMusic();
        LoadSidebarThenHeldScans().Forget();
        LoadExcludedTracks().Forget();
        LoadMixes().Forget();
        WarnIfNoAudio();
    }

    private async Task LoadSidebarThenHeldScans()
    {
        await LoadSidebar();
        await CheckHeldScans();
    }

    /// <summary>The music here when Coral closed (resume.json); used once, at the first sign-in.</summary>
    public PlayerState? ResumeState { get; set; }

    /// <summary>The queue, the track and the position as they were, paused.</summary>
    private void ResumeMusic()
    {
        if (ResumeState is not { } state) return;
        ResumeState = null;
        Console.Error.WriteLine($"[Coral] carrying on with the queue of {state.Queue.Count} at {state.Position:0} s, paused");
        Player.Resume(state with { Playing = false });
    }

    /// <summary>
    /// For the update check: the version of the standalone server this app talks to (null with the built-in server,
    /// which ships with the app). Offline, the version read last.
    /// </summary>
    public async Task<string?> UpdateServerVersion()
    {
        if (OnThisComputer) return null;
        if (Api is { } api)
        {
            try
            {
                var version = (await api.ServerVersion()).Version;
                if (version != Prefs.LastServerVersion)
                    Avalonia.Threading.Dispatcher.UIThread.Post(() => SavePrefs(Prefs with { LastServerVersion = version }));
                return version;
            }
            catch (CoralApiException e)
            {
                Console.Error.WriteLine($"[Coral] updates: the server's version: {e.Message}");
            }
        }
        return Prefs.LastServerVersion;
    }

    /// <summary>When the audio engine didn't load, the dialog over Home, once per launch.</summary>
    internal void WarnIfNoAudio()
    {
        if (Player.CanPlayHere || _warnedNoAudio) return;
        _warnedNoAudio = true;
        Modal = new AudioEngineDialog(Player.EngineFailure ?? new AudioEngineFailure(AudioEngineProblem.NotFound, LibMpv.FileName, []),
            () => FileReveal.Show(LogFile.CurrentPath));
    }
    private bool _warnedNoAudio;

    /// <summary>
    /// Settings' Sign out: it deletes the downloads, so it asks first when there are any on this computer. Off while it
    /// waits for the server.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanSignOut))]
    private Task SignOutHere() => Guarded(async () =>
    {
        if (Downloads.BytesOnDisk is not (> 0 and var bytes))
        {
            if (await SignOutNow() is { } problem) ShowToast(new ToastViewModel(null, problem, null));
            return;
        }
        Modal = SignOutQuestion(bytes, async () =>
        {
            // The dialog stays open and shows it.
            if (await SignOutNow() is { } problem) throw new CoralApiException(new ApiError { Error = problem });
        });
    });

    private bool CanSignOut => !SigningOut && !RemovingDownloads;

    /// <summary>Sign out is emptying the list of downloads, before it ends the session.</summary>
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SignOutHereCommand))] private bool _removingDownloads;

    /// <summary>
    /// Deletes the downloads, ends this device's session on the server, then shows the sign-in screen and stays there. It
    /// waits for the server at most <see cref="SignOutWait"/>; the request goes on after that. Offline it sends nothing and
    /// waits for nothing: the server's session ends when its token runs out.
    /// </summary>
    /// <returns>Why the downloads couldn't be deleted (nothing changed then: still signed in), or null.</returns>
    private async Task<string?> SignOutNow()
    {
        var api = Api;
        // One after the other, so a start after closing Coral while it waits shows the sign-in page and has no downloads.
        ClearResult cleared;
        RemovingDownloads = true;
        try { cleared = await Downloads.Clear(); }
        finally { RemovingDownloads = false; }
        if (cleared.Problem is not null) return cleared.Problem;
        // The server ended the session meanwhile, and the user signed in again: that session stays.
        if (Api is not null && Api != api && !UsesThisComputer) return null;
        _sessions.Save(null);
        Modal = null;
        if (api is not null && !Offline)
        {
            SigningOut = true;
            try { await Task.WhenAny(EndSession(api, cleared.JobsCancelled), Task.Delay(SignOutWait, Player.Time)); }
            finally { SigningOut = false; }
        }
        // Another library may be open by now (Use this computer, or the session ended and the user signed in again).
        if (Api == api) SignOut();
        return null;
    }

    /// <summary>The longest Sign out waits for the server; the last play's report and the download jobs get the first half.</summary>
    internal static readonly TimeSpan SignOutWait = TimeSpan.FromSeconds(2);
    /// <summary>Sign out is waiting for the server: a refreshed token isn't saved any more.</summary>
    [ObservableProperty] [NotifyCanExecuteChangedFor(nameof(SignOutHereCommand))] private bool _signingOut;

    private async Task EndSession(ICoralApi api, Task jobsCancelled)
    {
        // The play heard here is reported, and the download jobs end, while the session still works.
        await Task.WhenAny(Task.WhenAll(Player.EndPlay(), jobsCancelled), Task.Delay(SignOutWait / 2, Player.Time));
        try { await api.Logout(); }
        catch (Exception e) { Guard.Log("logout", e); }
    }

    /// <summary>The session is over: the sign-in page. The downloads stay, for the same account's next sign-in.</summary>
    public void SignOut()
    {
        _sessions.Save(null);
        Close();
        // Only whether Sign in is enabled: nothing signs in until the user presses Sign in.
        SignIn.CheckLocal();
    }

    /// <summary>Closes the signed-in library without signing out (switching keeps both sessions).</summary>
    private void Close()
    {
        Setup = null;
        PlayOn.Disconnect().Forget();
        StopListening().Forget();
        SignIn.Password = "";
        ForgetGpuOffer();
        _addMusicWaits = false;
        StopConversions();
        Modal = null;
        Toast = null;
        // Nothing of this user's listening is left for the next one: the player bar and the queue are cleared.
        Player.Reset();
        Api = null;
        // After the API is gone, so the closed library's pages don't take it as their server answering again.
        Offline = false;
        UsesThisComputer = false;
        OnThisComputer = false;
        Player.ThisComputer = null;
        MissingFolders.Clear();
        _folderWatch++;
        OnPropertyChanged(nameof(HasMissingFolder));
        CurrentPage = null;
        Playlists.Clear();
        IsAdmin = false;
        ClearExcluded();
        ClearMixes();
        Username = "";
        _history.Clear();
        _at = -1;
    }

    // MARK: Sidebar

    public ObservableCollection<SidebarPlaylist> Playlists { get; } = [];

    public async Task LoadSidebar()
    {
        if (Api is not { } api) return;
        try
        {
            var lists = await api.Playlists();
            Playlists.ShowInstead(lists.Select(p => new SidebarPlaylist(p, Mosaic(p.Artworks))).ToList());
            NowPlaying.RefreshPlayingFrom();
            LightPlaylistRow();
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] playlists: {e.Message}");
        }
        try
        {
            var me = await api.Me();
            // The session can have ended meanwhile. The owner of the library on this computer has no downloads.
            if (Api == api && !UsesThisComputer) Downloads.Identified(me.Id).Forget();
            IsAdmin = me.Role == UserRole.Admin;
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] role: {e.Message}");
        }
    }

    public IReadOnlyList<Uri> Mosaic(IReadOnlyList<ArtworkDto> artworks) =>
        artworks.Select(a => Api?.Resolve(a.Small)).OfType<Uri>().Take(4).ToList();

    [ObservableProperty] private string _searchText = "";

    partial void OnSearchTextChanged(string value)
    {
        if (!IsSignedIn) return;
        if (CurrentPage is SearchPageViewModel search)
            search.Query = value;
        else if (!string.IsNullOrWhiteSpace(value))
            Navigate(new SearchPageViewModel(this) { Query = value });
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = "";

    /// <summary>What was opened from search, for this server and user.</summary>
    public RecentSearches RecentSearches { get; }

    /// <summary>A click or Down in the empty search field: the Search page, which shows Recent searches.</summary>
    public SearchPageViewModel? OpenSearch()
    {
        if (!IsSignedIn) return null;
        if (CurrentPage is SearchPageViewModel open) return open;
        var page = new SearchPageViewModel(this) { Query = SearchText };
        Navigate(page);
        return page;
    }

    // MARK: Navigation

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Section))] [NotifyPropertyChangedFor(nameof(RailMenuLit))] [NotifyPropertyChangedFor(nameof(RailSection))] private PageViewModel? _currentPage;

    partial void OnCurrentPageChanged(PageViewModel? value)
    {
        LightPlaylistRow();
        // A pick belongs to the page it was made on.
        ClearPick();
    }

    private void LightPlaylistRow()
    {
        var open = (CurrentPage as PlaylistPageViewModel)?.Id;
        foreach (var p in Playlists) p.IsActive = p.Playlist.Id == open;
    }
    public NavSection Section => CurrentPage?.Section ?? NavSection.None;

    /// <summary>The rail's lit item: as the sidebar, but a playlist lights Playlists (the rail has no playlist rows).</summary>
    public NavSection RailSection => CurrentPage is PlaylistPageViewModel ? NavSection.Playlists : Section;

    public bool CanGoBack => _at > 0;
    public bool CanGoForward => _at < _history.Count - 1;

    public void Navigate(PageViewModel page)
    {
        if (_at < _history.Count - 1) _history.RemoveRange(_at + 1, _history.Count - _at - 1);
        _history.Add(page);
        _at = _history.Count - 1;
        Show(page);
    }

    [RelayCommand]
    private void GoBack()
    {
        if (!CanGoBack) return;
        _at--;
        Show(_history[_at]);
    }

    [RelayCommand]
    private void GoForward()
    {
        if (!CanGoForward) return;
        _at++;
        Show(_history[_at]);
    }

    private void Show(PageViewModel page)
    {
        CurrentPage = page;
        OnPropertyChanged(nameof(CanGoBack));
        OnPropertyChanged(nameof(CanGoForward));
        Lighting?.SetPage(page.LightingCover, page.HasWash);
        // The field shows the page's text again on the way back to Search, and is empty elsewhere.
        var text = page is SearchPageViewModel { Query: var query } ? query : "";
        if (SearchText != text)
        {
#pragma warning disable MVVMTK0034 // set the field so the setter doesn't navigate or search again
            _searchText = text;
#pragma warning restore MVVMTK0034
            OnPropertyChanged(nameof(SearchText));
        }
        // Another Search page may have changed Recent searches since this one was built.
        if (page is SearchPageViewModel search) search.RefreshRecent();
        page.EnsureLoaded().Forget();
    }

    [RelayCommand] private void GoHome() => Navigate(new HomePageViewModel(this));
    [RelayCommand] private void GoPlaylists() => Navigate(new PlaylistsPageViewModel(this));
    [RelayCommand] private void GoDownloads() => Navigate(new DownloadsPageViewModel(this));
    [RelayCommand] private void GoQueue() => Navigate(new QueuePageViewModel(this));
    [RelayCommand] private void GoArtists() => Navigate(new ArtistsPageViewModel(this));
    [RelayCommand] private void GoAlbums() => Navigate(new AlbumsPageViewModel(this));
    [RelayCommand] private void GoFavourites() => Navigate(new FavouritesPageViewModel(this));
    [RelayCommand] private void GoRecentlyPlayed() => Navigate(new RecentlyPlayedPageViewModel(this));
    [RelayCommand] private void GoMixes() => Navigate(new MixesPageViewModel(this));
    [RelayCommand] private void GoTracks() => Navigate(new TracksPageViewModel(this));
    [RelayCommand] private void OpenSidebarPlaylist(SidebarPlaylist p) => OpenPlaylist(p.Playlist.Id, p.Name);
    public void OpenPlaylist(Guid id, string name) => Navigate(new PlaylistPageViewModel(this, id, name));
    public void OpenAlbum(Guid id) => Navigate(new AlbumPageViewModel(this, id));
    /// <param name="atDiscography">Opens the page at its Discography heading (the album page's See discography).</param>
    public void OpenArtist(Guid id, string name, bool atDiscography = false) =>
        Navigate(new ArtistPageViewModel(this, id, name) { AtDiscography = atDiscography });

    [RelayCommand]
    private void OpenPlayingArtist()
    {
        var artists = Player.Current?.Track.Artists;
        var a = artists?.FirstOrDefault(x => x.Role == ArtistRole.Main) ?? artists?.FirstOrDefault();
        if (a is not null) OpenArtist(a.Id, a.Name);
    }

    // MARK: Shared helpers

    /// <summary>An album's cover by id (the artwork endpoint needs no token; 404 when there is none).</summary>
    public Uri? AlbumArt(Guid albumId, string size = "Small") =>
        Api?.Resolve($"api/Artwork?albumId={albumId}&size={size}{(_coverChanges.TryGetValue(albumId, out var changes) ? $"&v={changes}" : "")}");

    public Uri? Art(ArtworkDto? artwork, bool large = false) => Api?.Resolve(large ? artwork?.Original : artwork?.Medium);

    /// <summary>An album card reads "Artist · Year" unless a page gives its own subtitle.</summary>
    public CardViewModel AlbumCard(SimpleAlbumDto a, string? subtitle = null)
    {
        var line = subtitle ?? a.ArtistLine();
        return new(a.Name, line, Art(a.Artworks), null, () => OpenAlbum(a.Id))
        {
            Target = AlbumTarget(a),
            Year = subtitle is null && a.ReleaseYear > 0 ? (line.Length > 0 ? " · " : "") + a.ReleaseYear : null,
        };
    }

    public static AlbumTarget AlbumTarget(SimpleAlbumDto a) => new(a.Id, a.Name, a.Artists, a.Artworks, Type: a.Type);

    public ArtistCellViewModel ArtistCell(ArtistListItemDto a) => new(a.Name, a.ReleaseCount, () => OpenArtist(a.Id, a.Name)) { Id = a.Id };

    // MARK: Player

    partial void OnNowPlayingOpenChanged(bool value) => CurrentPage?.ColumnsChanged();

    /// <summary>
    /// The tablet layout (a window under 1024 wide, in the app's own units): the icon rail, the page's own search field,
    /// the narrower player bar and the Up next panel over the content. Set by the main window.
    /// </summary>
    [ObservableProperty] private bool _tablet;

    partial void OnTabletChanged(bool value) => PlaceVolume();
    partial void OnOnThisComputerChanged(bool value) => PlaceVolume();

    /// <summary>The tablet layout has the volume in the Play on menu. The library on this computer has no such menu.</summary>
    private void PlaceVolume() => PlayOn.BarHasVolume = !Tablet || OnThisComputer;

    /// <summary>The icon rail shows: the tablet layout, or the sidebar pulled in. Set by the main window.</summary>
    [ObservableProperty] private bool _railShown;

    /// <summary>Under this width the window uses the tablet layout.</summary>
    public const double TabletBelow = 1024;

    /// <summary>The widths the user chose for the sidebar and Up next, saved with the other preferences.</summary>
    public double SidebarWidth
    {
        get => BarWidths.Sidebar.Saved(Prefs.SidebarWidth);
        set => SavePrefs(Prefs with { SidebarWidth = value });
    }

    public double UpNextWidth
    {
        get => BarWidths.UpNext.Saved(Prefs.UpNextWidth);
        set => SavePrefs(Prefs with { UpNextWidth = value });
    }

    [RelayCommand] private void GoSearch() => OpenSearch();

    /// <summary>The rail's initial circle lights for the pages its menu opens.</summary>
    public bool RailMenuLit => Section is NavSection.Favourites or NavSection.RecentlyPlayed or NavSection.Downloads or NavSection.Settings;

    /// <summary>The rail's initial circle: the pages the rail has no room for, and Settings.</summary>
    public IReadOnlyList<MenuEntry> RailMenu()
    {
        var menu = new List<MenuEntry> { MenuEntry.Header(Username) };
        menu.Add(new("Favourites", Theme.Icons.Heart, () => GoFavourites()));
        menu.Add(new("Recently played", Theme.Icons.Clock, () => GoRecentlyPlayed()));
        if (HasDownloads) menu.Add(new("Downloads", Theme.Icons.Download, () => GoDownloads()));
        menu.Add(MenuEntry.Separator);
        if (Updates.HasNotice) menu.Add(new("Update available", Theme.Icons.ArrowUp, () => GoUpdate()));
        menu.Add(new("Settings", Theme.Icons.Settings, () => GoSettings()));
        return menu;
    }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CardColumns))] private bool _nowPlayingOpen;

    private double? _contentWidth;

    /// <summary>The content column's width (the window less the sidebar and the Up next panel), set by the main window.</summary>
    public double ContentWidth
    {
        get => _contentWidth ?? (NowPlayingOpen ? 840 : 1200);
        set
        {
            var before = CardColumns;
            if (!SetProperty(ref _contentWidth, value)) return;
            CurrentPage?.WidthChanged();
            if (CardColumns == before) return;
            OnPropertyChanged(nameof(CardColumns));
            CurrentPage?.ColumnsChanged();
        }
    }

    /// <summary>
    /// Card grids fill the content width: 150px minimum cards with a 24 gap, inside the 32 gutters. 6 columns at 1440
    /// wide, 4 with the Up next panel open or at the 1024 minimum.
    /// </summary>
    public int CardColumns => Columns(ContentWidth);

    public static int Columns(double contentWidth) => Math.Max(1, (int)((contentWidth - PageMargins + 24) / (150 + 24)));

    /// <summary>The 32 gutters at both sides of a page.</summary>
    public const double PageMargins = 2 * 32;

    [RelayCommand]
    private void ToggleNowPlaying() => NowPlayingOpen = !NowPlayingOpen && Player.Current is not null;

    private Guid? _lastAlbum;

    private void OnPlayerChanged()
    {
        DismissWhenMusicPlays();
        var album = Player.Current?.Track.Album.Id;
        if (album != _lastAlbum)
        {
            _lastAlbum = album;
            Lighting?.SetNow(album is { } id ? AlbumArt(id, "Medium") : null);
        }
        if (Player.Current is null) NowPlayingOpen = false;
        LoadPlayingMix().Forget();
        CurrentPage?.PlayerChanged();
        NowPlaying.Refresh();
    }

    /// <summary>Plays tracks with each one's album cover.</summary>
    public void Play(IReadOnlyList<SimpleTrackDto> tracks, int start, PlaybackContext? context) =>
        Player.Play(tracks, t => null, start, context);

    /// <summary>The queue holds at most this many tracks of a long list (Tracks, Search) from the clicked row on.</summary>
    public const int QueueMax = 500;

    /// <summary>And up to this many before the clicked row, for Previous.</summary>
    public const int QueueBefore = 100;

    /// <summary>
    /// Plays the tracks that are here at once; the rest of the list joins the queue around them when it comes, and the
    /// playing track goes on. Pause, seek and skip don't matter. A play or a queue change by the user does: then the
    /// rest is dropped.
    /// </summary>
    public async Task PlayThenFill(IReadOnlyList<SimpleTrackDto> here, int start, PlaybackContext context, Func<Task<QueueRest>> load)
    {
        var n = ++_plays;
        Play(here, start, context);
        var started = Queued();
        await Guarded(async () =>
        {
            var rest = await load();
            if (n == _plays && Player.Current is { Auto: false } && Queued().SetEquals(started)) Player.FillAround(rest.Before, rest.After);
        });

        HashSet<Guid> Queued() => Player.Queue.Where(q => !q.Auto).Select(q => q.Id).ToHashSet();
    }

    private int _plays;

    /// <summary>
    /// Plays what the server answers from start. Another play started while it loads wins: a later click here counts up, and any
    /// other play replaces the queue's first entry. Then this answer is dropped. A failed answer shows its toast and leaves
    /// the queue as it was. <paramref name="shuffle"/>: shuffle on, from a random track (Shuffle buttons).
    /// </summary>
    /// <param name="failed">The page's own failure line; null says what went wrong.</param>
    public async Task PlayFromServer(Func<Task<IReadOnlyList<SimpleTrackDto>>> load, int start, PlaybackContext context, bool shuffleOff,
        bool shuffle = false, string? failed = null)
    {
        var n = ++_plays;
        var before = Player.Queue.FirstOrDefault()?.Id;
        await Guarded(async () =>
        {
            var tracks = await load();
            if (tracks.Count == 0 || n != _plays || Player.Queue.FirstOrDefault()?.Id != before) return;
            if (shuffle)
            {
                Player.ShufflePlay(tracks.Select(t => new QueueItem(t, null)).ToList(), context);
                return;
            }
            if (shuffleOff) Player.Shuffle = false;
            Play(tracks, start, context);
        }, failed: failed);
    }
}
