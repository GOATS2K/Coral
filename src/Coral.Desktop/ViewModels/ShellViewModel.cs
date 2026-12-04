using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>A playlist in the sidebar (44px row, 32px 2×2 mosaic).</summary>
public sealed partial class SidebarPlaylist(PlaylistSummaryDto playlist, IReadOnlyList<Uri> mosaic)
{
    public PlaylistSummaryDto Playlist { get; } = playlist;
    public string Name => Playlist.Name;
    public IReadOnlyList<Uri> Mosaic { get; } = mosaic;
}

/// <summary>
/// The main window: session, sidebar, navigation (back/forward history), the player and the Now playing panel.
/// </summary>
public sealed partial class ShellViewModel : ObservableObject
{
    private readonly SessionStore _sessions;
    private readonly List<PageViewModel> _history = [];
    private int _at = -1;

    public ShellViewModel(Player player, SessionStore sessions, Lighting? lighting)
    {
        Player = player;
        _sessions = sessions;
        Lighting = lighting;
        NowPlaying = new NowPlayingViewModel(this);
        SignIn = new SignInViewModel(this);
        Player.QueueChanged += (_, _) => OnPlayerChanged();
    }

    public Player Player { get; }
    public Lighting? Lighting { get; }
    public NowPlayingViewModel NowPlaying { get; }
    public SignInViewModel SignIn { get; }

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(IsSignedIn))] private ICoralApi? _api;
    public bool IsSignedIn => Api is not null;

    [ObservableProperty] private string _username = "";
    public string Initial => Username.Length > 0 ? Username[..1].ToUpperInvariant() : "";

    partial void OnUsernameChanged(string value) => OnPropertyChanged(nameof(Initial));

    // MARK: Session

    /// <summary>Restores the saved session; in dev builds, CORAL_DEV_SERVER/USER/PASSWORD sign in without the form.</summary>
    public async Task Start()
    {
        if (_sessions.Load() is { } saved && CoralApi.Normalize(saved.Server) is { } server)
        {
            SignIn.Server = saved.Server;
            Open(server, saved);
            return;
        }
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

    internal void SignedIn(Uri server, string typedServer, LoginResponse login)
    {
        var session = new StoredSession(typedServer, login.User.Username, login.DeviceId, login.AccessToken ?? "", login.RefreshToken);
        _sessions.Save(session);
        Open(server, session);
    }

    private void Open(Uri server, StoredSession session)
    {
        Username = session.Username;
        Api = new CoralApi(server, new Tokens(session.AccessToken, session.RefreshToken),
            onTokens: t => _sessions.Save(session with { AccessToken = t.Access, RefreshToken = t.Refresh }),
            onSignedOut: () => Avalonia.Threading.Dispatcher.UIThread.Post(SignOut));
        _history.Clear();
        _at = -1;
        GoHome();
        _ = LoadSidebar();
    }

    public void SignOut()
    {
        _sessions.Save(null);
        Player.SetPaused(true);
        Api = null;
        CurrentPage = null;
        Playlists.Clear();
    }

    // MARK: Sidebar

    public ObservableCollection<SidebarPlaylist> Playlists { get; } = [];

    public async Task LoadSidebar()
    {
        if (Api is not { } api) return;
        try
        {
            var lists = await api.Playlists();
            Playlists.Clear();
            foreach (var p in lists)
                Playlists.Add(new SidebarPlaylist(p, Mosaic(p.Artworks)));
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] playlists: {e.Message}");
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

    // MARK: Navigation

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(Section))] private PageViewModel? _currentPage;
    public NavSection Section => CurrentPage?.Section ?? NavSection.None;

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
        Lighting?.SetPage(page.LightingCover);
        if (page is not SearchPageViewModel && SearchText.Length > 0)
        {
#pragma warning disable MVVMTK0034 // set the field so the setter doesn't navigate back to Search
            _searchText = "";
#pragma warning restore MVVMTK0034
            OnPropertyChanged(nameof(SearchText));
        }
        _ = page.EnsureLoaded();
    }

    [RelayCommand] private void GoHome() => Navigate(new HomePageViewModel(this));
    [RelayCommand] private void GoPlaylists() => Navigate(new PlaylistsPageViewModel(this));
    [RelayCommand] private void GoQueue() => Navigate(new QueuePageViewModel(this));
    [RelayCommand] private void GoArtists() => Navigate(new ArtistsPageViewModel(this));
    [RelayCommand] private void GoAlbums() => Navigate(new AlbumsPageViewModel(this));
    [RelayCommand] private void GoFavourites() => Navigate(new FavouritesPageViewModel(this));
    [RelayCommand] private void GoRecentlyPlayed() => Navigate(new RecentlyPlayedPageViewModel(this));
    [RelayCommand] private void GoTracks() => Navigate(new TracksPageViewModel(this));
    [RelayCommand] private void OpenSidebarPlaylist(SidebarPlaylist p) => OpenPlaylist(p.Playlist.Id, p.Name);
    public void OpenPlaylist(Guid id, string name) => Navigate(new PlaylistPageViewModel(this, id, name));
    public void OpenDiscography(Guid artistId, string name) => Navigate(new DiscographyPageViewModel(this, artistId, name));
    public void OpenAlbum(Guid id) => Navigate(new AlbumPageViewModel(this, id));
    public void OpenArtist(Guid id, string name) => Navigate(new ArtistPageViewModel(this, id, name));

    [RelayCommand]
    private void OpenPlayingArtist()
    {
        var artists = Player.Current?.Track.Artists;
        var a = artists?.FirstOrDefault(x => x.Role == ArtistRole.Main) ?? artists?.FirstOrDefault();
        if (a is not null) OpenArtist(a.Id, a.Name);
    }

    // MARK: Shared helpers

    /// <summary>An album's cover by id (the artwork endpoint needs no token; 404 when there is none).</summary>
    public Uri? AlbumArt(Guid albumId, string size = "Small") => Api?.Resolve($"api/Artwork?albumId={albumId}&size={size}");

    public Uri? Art(ArtworkDto? artwork, bool large = false) => Api?.Resolve(large ? artwork?.Original : artwork?.Medium);

    public CardViewModel AlbumCard(SimpleAlbumDto a, string? subtitle = null) =>
        new(a.Name, subtitle ?? a.ArtistLine(), Art(a.Artworks), null, () => OpenAlbum(a.Id));

    public ArtistCellViewModel ArtistCell(SimpleArtistDto a, IReadOnlyDictionary<Guid, int> albumCounts) =>
        new(a.Name, albumCounts.GetValueOrDefault(a.Id), () => OpenArtist(a.Id, a.Name));

    // MARK: Player

    partial void OnNowPlayingOpenChanged(bool value) => CurrentPage?.Resort();

    [ObservableProperty] [NotifyPropertyChangedFor(nameof(CardColumns))] private bool _nowPlayingOpen;

    /// <summary>Card rows: 6 per row, 4 while the Now playing panel takes 360px.</summary>
    public int CardColumns => NowPlayingOpen ? 4 : 6;

    [RelayCommand]
    private void ToggleNowPlaying() => NowPlayingOpen = !NowPlayingOpen && Player.Current is not null;

    private Guid? _lastAlbum;

    private void OnPlayerChanged()
    {
        var album = Player.Current?.Track.Album.Id;
        if (album != _lastAlbum)
        {
            _lastAlbum = album;
            Lighting?.SetNow(album is { } id ? AlbumArt(id, "Medium") : null);
        }
        if (Player.Current is null) NowPlayingOpen = false;
        CurrentPage?.PlayerChanged();
        NowPlaying.Refresh();
    }

    /// <summary>Plays tracks with each one's album cover.</summary>
    public void Play(IReadOnlyList<SimpleTrackDto> tracks, int start, PlaybackContext? context, Guid? playlist = null) =>
        Player.Play(tracks, t => null, start, context, playlist);
}
