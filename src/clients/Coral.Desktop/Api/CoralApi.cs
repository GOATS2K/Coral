using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Coral.Desktop.Api;

/// <summary>A failed API call, carrying the server's <see cref="ApiError"/> (or one written for the failure).</summary>
public sealed class CoralApiException(ApiError error, HttpStatusCode? status = null, Exception? inner = null)
    : Exception(error.Error, inner)
{
    public ApiError Error { get; } = error;
    public HttpStatusCode? Status { get; } = status;
    /// <summary>The server answered /api/Auth/status with requiresSetup.</summary>
    public bool NeedsSetup { get; init; }
    /// <summary>Why the batch of music folders wasn't added: a problem for each folder that can't be.</summary>
    public IReadOnlyList<FolderProblem>? FolderProblems { get; init; }
    public bool Unreachable => Status is null && !NeedsSetup;
    public bool Unauthorized => Status == HttpStatusCode.Unauthorized;

    public static CoralApiException UnreachableServer(Exception inner) =>
        new(new ApiError { Error = "Couldn’t reach the server. Check the address and that Coral is running." }, null, inner);
}

/// <summary>The access and refresh tokens of a signed-in device.</summary>
public sealed record Tokens(string Access, string? Refresh);

/// <summary>The calls the app makes. An interface so view models and the player can be tested with substitutes.</summary>
public interface ICoralApi
{
    Uri Base { get; }
    Task<IReadOnlyList<SimpleAlbumDto>> RecentlyAddedAlbums(CancellationToken ct = default);
    Task<IReadOnlyList<RecentlyPlayedDto>> RecentlyPlayed(int limit, CancellationToken ct = default);
    Task<IReadOnlyList<AlbumRecommendationDto>> AlbumRecommendations(int limit, CancellationToken ct = default);
    Task<IReadOnlyList<SimpleAlbumDto>> MostPlayedAlbums(int limit, CancellationToken ct = default);
    Task<SimpleAlbumDtoPaginatedQuery> Albums(int limit, int offset, CancellationToken ct = default);
    Task<AlbumDto> Album(Guid id, CancellationToken ct = default);
    Task<IReadOnlyList<AlbumRecommendationDto>> RecommendationsForAlbum(Guid id, CancellationToken ct = default);
    Task<ArtistDto> Artist(Guid id, CancellationToken ct = default);
    /// <summary>The artist's releases with their tracks, in the artist page's order, a page at a time.</summary>
    Task<AlbumDtoPaginatedQuery> Discography(Guid id, int offset, int limit, CancellationToken ct = default);
    Task<PlayedTrackDtoPaginatedQuery> MostPlayedArtistTracks(Guid id, int limit, CancellationToken ct = default);
    Task<IReadOnlyList<PlaylistSummaryDto>> Playlists(CancellationToken ct = default);
    Task<FavoritesSummaryDto> FavoritesSummary(CancellationToken ct = default);
    Task<PlaylistDto> Playlist(Guid id, CancellationToken ct = default);
    Task<PlaylistDto> FavoriteTracks(CancellationToken ct = default);
    Task<IReadOnlyList<SimpleAlbumDto>> FavoriteAlbums(CancellationToken ct = default);
    Task<IReadOnlyList<ArtistListItemDto>> FavoriteArtists(CancellationToken ct = default);
    /// <summary>Every album at once (the Albums page sorts on the client, like iOS).</summary>
    Task<IReadOnlyList<SimpleAlbumDto>> AllAlbums(CancellationToken ct = default);
    Task<ArtistListItemDtoPaginatedQuery> Artists(int limit, int offset, CancellationToken ct = default);
    /// <summary>Every track at once.</summary>
    Task<IReadOnlyList<TrackDto>> AllTracks(CancellationToken ct = default);
    /// <summary>These tracks as they are now, in no order; one the library doesn't have is left out.</summary>
    Task<IReadOnlyList<SimpleTrackDto>> ReadTracks(IReadOnlyList<Guid> trackIds, CancellationToken ct = default);
    /// <summary>One page of the Tracks list, sorted, found and filtered on the server, with the total for this Find and filter.</summary>
    Task<TrackPageDto> TrackPage(TrackSort sort, string find, int offset, int limit, CancellationToken ct = default, ViewModels.TrackMix? mix = null);
    /// <summary>The ids of a range of the Tracks list, in its sort, Find and filter: a pick over rows not loaded.</summary>
    Task<IReadOnlyList<Guid>> TrackIds(TrackSort sort, string find, int offset, int count, CancellationToken ct = default, ViewModels.TrackMix? mix = null);
    /// <summary>
    /// Up to <paramref name="limit"/> tracks in random order. Empty Find and no filter: the library without tracks over 20 minutes
    /// and hidden tracks; else exactly the Tracks list's matches.
    /// </summary>
    Task<IReadOnlyList<SimpleTrackDto>> Shuffle(string find, int limit, CancellationToken ct = default, ViewModels.TrackMix? mix = null);
    Task<SearchResult> Search(string query, SearchType type, int limit, CancellationToken ct = default);
    /// <summary>A later page of one type's matches. Unlike the first (<see cref="Search"/>), it isn't saved for offline.</summary>
    Task<SearchResult> SearchPage(string query, SearchType type, int offset, int limit, CancellationToken ct = default);
    Task<IReadOnlyList<SimpleTrackDto>> RecommendationsForTrack(Guid id, CancellationToken ct = default);
    /// <summary>Tracks like the playlist's that aren't in it, most shared first (the server ranks them, up to 50).</summary>
    Task<IReadOnlyList<SimpleTrackDto>> RecommendationsForPlaylist(Guid id, CancellationToken ct = default);
    /// <summary>Track radio: the track, then up to 50 similar tracks. 404 with nothing similar, 503 without sound analysis.</summary>
    Task<IReadOnlyList<SimpleTrackDto>> RadioForTrack(Guid id, CancellationToken ct = default);
    /// <summary>The path of the track's file on the server's disk. Admins only (403 otherwise), 404 for an unknown track.</summary>
    Task<TrackFileDto> TrackFile(Guid id, CancellationToken ct = default);
    /// <summary>The name, size and audio MD5 of the track's file, and its folder for admins.</summary>
    Task<TrackFileInfoDto> TrackFileInfo(Guid id, CancellationToken ct = default);
    /// <summary>The tracks the user hid from recommendations, newest first.</summary>
    Task<IReadOnlyList<ExcludedTrackDto>> ExcludedTracks(CancellationToken ct = default);
    /// <summary>"Don’t recommend this track".</summary>
    Task ExcludeTrack(Guid trackId, CancellationToken ct = default);
    Task<MixListDto> Mixes(CancellationToken ct = default);
    /// <summary>Every track in Mixes, longest first.</summary>
    Task<IReadOnlyList<TrackDto>> MixTracks(CancellationToken ct = default);
    /// <summary>Puts tracks in Mixes or takes them out. Their tracklists stay stored.</summary>
    Task MarkMixes(IReadOnlyList<Guid> trackIds, bool isMix, CancellationToken ct = default);
    Task<MixDto> Mix(Guid trackId, CancellationToken ct = default);
    Task MakeTracklists(IReadOnlyList<Guid> trackIds, CancellationToken ct = default);
    Task FindTracksAgain(Guid trackId, CancellationToken ct = default);
    /// <summary>Saves the whole tracklist. 409 when it changed since the revision sent.</summary>
    Task<MixDto> SaveTunes(Guid trackId, MixTunesUpdateDto update, CancellationToken ct = default);
    /// <summary>Reads pasted text and finds its tunes in the library. Saves nothing.</summary>
    Task<MixImportDto> ReadTracklist(Guid trackId, string text, CancellationToken ct = default);
    Task<string> TracklistText(Guid trackId, CancellationToken ct = default);
    /// <summary>Removes a tracklist (the server keeps its lines), or hides the offer.</summary>
    Task RemoveTracklist(Guid trackId, CancellationToken ct = default);
    /// <summary>Undo for a hidden offer.</summary>
    Task OfferTracklist(Guid trackId, CancellationToken ct = default);
    /// <summary>"Recommend this track again" / "Recommend again".</summary>
    Task IncludeTrack(Guid trackId, CancellationToken ct = default);
    /// <param name="start">Where a converted stream may begin, in seconds of the track. The answer's start says where it does.</param>
    Task<StreamDto> Stream(Guid trackId, string delivery, string quality, int start = 0, CancellationToken ct = default);
    /// <summary>An HLS stream's playlist: the parts the server has so far, and an end mark once it has them all.</summary>
    Task<string> StreamPlaylist(Uri stream, CancellationToken ct = default);
    /// <summary>
    /// POST api/history/plays. Give the play a new <see cref="LogPlayRequest.Id"/>: <see cref="UpdatePlay"/> reports its
    /// listened time. A recommended play sends its seed (at most one of SeedTrackId and SeedPlaylistId).
    /// </summary>
    Task LogPlay(LogPlayRequest play, CancellationToken ct = default);
    /// <summary>The total seconds really heard so far in a play logged with an id. The server keeps the highest value.</summary>
    Task UpdatePlay(Guid playId, int listenedSeconds, CancellationToken ct = default);
    Task SetFavoriteTrack(Guid trackId, bool favorite, CancellationToken ct = default);
    Task SetFavoriteAlbum(Guid albumId, bool favorite, CancellationToken ct = default);
    Task SetFavoriteArtist(Guid artistId, bool favorite, CancellationToken ct = default);
    Task<UserDto> Me(CancellationToken ct = default);

    // Playlists (Add to playlist and the playlist dialogs)
    Task<PlaylistDto> CreatePlaylist(string name, IReadOnlyList<Guid>? trackIds, CancellationToken ct = default);
    /// <param name="position">The 0-based place of the first one; null: at the end.</param>
    Task<PlaylistDto> AddToPlaylist(Guid playlistId, IReadOnlyList<Guid> trackIds, CancellationToken ct = default, int? position = null);
    Task<PlaylistDto> RemoveFromPlaylist(Guid playlistId, Guid playlistTrackId, CancellationToken ct = default);
    /// <summary>Moves one entry (not a track: a track can be in a playlist twice) to a 0-based position.</summary>
    Task<PlaylistDto> MovePlaylistTrack(Guid playlistId, Guid playlistTrackId, int position, CancellationToken ct = default);
    Task<PlaylistDto> RenamePlaylist(Guid playlistId, string name, CancellationToken ct = default);
    Task DeletePlaylist(Guid playlistId, CancellationToken ct = default);

    // Settings
    Task<IReadOnlyList<DeviceDto>> Devices(CancellationToken ct = default);
    Task SignOutDevice(Guid deviceId, CancellationToken ct = default);
    Task SignOutOtherDevices(CancellationToken ct = default);
    Task RenameDevice(Guid deviceId, string? name, CancellationToken ct = default);
    Task ChangePassword(string current, string fresh, CancellationToken ct = default);
    Task Logout(CancellationToken ct = default);
    Task<IReadOnlyList<MusicFolderDto>> MusicFolders(CancellationToken ct = default);
    /// <summary>
    /// Adds every folder, or none: then the exception has a problem for each folder that can't be added. The answer's
    /// <c>GpuOffer</c> is set when the scans wait for the GPU answer.
    /// </summary>
    Task<MusicFoldersAddedDto> AddMusicFolders(AddMusicFoldersRequest request, CancellationToken ct = default);
    /// <summary>What albums without a name are called in a folder.</summary>
    Task<FolderRemoval> CountRemoval(Guid id, CancellationToken ct = default);
    Task RemoveMusicFolder(Guid id, CancellationToken ct = default);
    Task<MusicFolderDto> ChangeMusicFolder(Guid id, AlbumsWithoutName albumsWithoutName, CancellationToken ct = default);
    /// <summary>The music in a folder that isn't added yet. Ask again once a second until it is done.</summary>
    Task<FolderCount> CountMusic(string path, CancellationToken ct = default);
    /// <summary>The server's drives, and the folders in one of its folders.</summary>
    Task<IReadOnlyList<string>> RootDirectories(CancellationToken ct = default);
    Task<IReadOnlyList<string>> ListDirectories(string path, CancellationToken ct = default);
    Task ScanAll(CancellationToken ct = default);
    /// <summary>The server's OS (paths compare by it). Never cached.</summary>
    Task<SystemInfoDto> SystemInfo(CancellationToken ct = default);
    Task<SoundAnalysisStatusDto> SoundAnalysis(CancellationToken ct = default);

    Task<LastFmDto> LastFm(CancellationToken ct = default);
    /// <summary>Starts connecting and answers Last.fm's page. 424 when the server can't reach Last.fm.</summary>
    Task<LastFmConnectDto> ConnectLastFm(CancellationToken ct = default);
    /// <summary>Stops waiting for Last.fm's page, or disconnects.</summary>
    Task DisconnectLastFm(CancellationToken ct = default);
    /// <summary>The offer to send the plays from before the connection.</summary>
    Task AnswerLastFmOffer(bool send, CancellationToken ct = default);

    // The NVIDIA GPU files (admins; others get 403).
    Task<GpuStatusDto> Gpu(CancellationToken ct = default);
    /// <summary>GET api/gpu, or null for any answer but OK (the server is restarting). Never throws for a failed answer; never cached.</summary>
    Task<GpuStatusDto?> ProbeGpu(CancellationToken ct = default);
    Task StartGpuDownload(CancellationToken ct = default);
    Task CancelGpuDownload(CancellationToken ct = default);
    Task RemoveGpuFiles(CancellationToken ct = default);
    /// <summary>No to the GPU offer: the held scans run on the CPU, and the server doesn't ask again.</summary>
    Task DeclineGpuOffer(CancellationToken ct = default);
    /// <summary>Stops the server so it starts again with the GPU files.</summary>
    Task RestartServer(CancellationToken ct = default);
    /// <summary>Settings › About: the server's version, commit and date. Older servers answer 404.</summary>
    Task<ServerVersionDto> ServerVersion(CancellationToken ct = default);

    // Artist names (admins; others get 403).
    Task<ArtistNames> ArtistNames(CancellationToken ct = default);
    /// <summary>Keep apart: the suggestion (either kind, "spelling:…" or "together:…") stops being suggested; the rule's id, for Undo.</summary>
    Task<Guid> KeepApart(string suggestion, CancellationToken ct = default);
    /// <summary>Merge wizard step 3: the releases a merge would change; saves nothing.</summary>
    Task<MergePreviewDto> MergePreview(Guid keep, IReadOnlyList<Guid> others, CancellationToken ct = default);
    /// <summary>Merges <paramref name="others"/> into <paramref name="keep"/>; the merge's id, for Undo and Unmerge.</summary>
    Task<Guid> MergeArtists(Guid keep, IReadOnlyList<Guid> others, CancellationToken ct = default);
    /// <summary>Make one artist: tags reading <paramref name="name"/> are never split; the rule's id. 404 when no tag contains it.</summary>
    Task<Guid> MakeOneArtist(string name, IReadOnlyList<Guid> alsoMerge, CancellationToken ct = default);
    /// <summary>Undo: unmerge, split again, or suggest a kept-apart group again.</summary>
    Task RemoveArtistNameRule(ArtistNameRuleKind kind, Guid rule, CancellationToken ct = default);
    /// <summary>Merge with…: artists whose name or merged-away spelling matches, with their release counts.</summary>
    Task<IReadOnlyList<ArtistListItemDto>> SearchArtists(string query, int limit, CancellationToken ct = default);
    /// <summary>Changes the server's config.json: only from the user's own action in Settings.</summary>
    Task SetSoundAnalysisConcurrency(int instances, CancellationToken ct = default);
    /// <summary>Analyse again (admins): key, BPM and mood. Answers how many tracks are queued.</summary>
    Task<AnalysisQueuedDto> AnalyseTrack(Guid trackId, CancellationToken ct = default);
    Task<AnalysisQueuedDto> AnalyseAlbum(Guid albumId, CancellationToken ct = default);

    // The tag editor (admins; others get 403).
    /// <summary>The tags of the tracks, in the order asked for.</summary>
    Task<IReadOnlyList<TrackTagsDto>> ReadTags(IReadOnlyList<Guid> trackIds, CancellationToken ct = default);
    /// <summary>One save, one undo, a result per file. A tag not sent stays; "" removes it.</summary>
    /// <param name="remember">False for "Save in Coral" in the not-saved dialog: where the next save goes stays.</param>
    Task<TagsSaveResultDto> SaveTags(IReadOnlyList<TrackTagsChangeDto> changes, SaveTarget saveTo, CancellationToken ct = default, bool remember = true);
    /// <summary>Which new file names can't be used, and why. Nothing changes.</summary>
    Task<NamesCheckDto> CheckNames(IReadOnlyList<TrackNameDto> names, CancellationToken ct = default);
    /// <summary>Renames the tracks' files in their folders: one save, one undo, a result per file.</summary>
    Task<TagsSaveResultDto> RenameFiles(IReadOnlyList<TrackNameDto> names, CancellationToken ct = default);
    /// <summary>The main artists, guests and remixers Coral reads from an artist and a title, as the scan will.</summary>
    Task<IReadOnlyList<CreditDto>> PreviewCredits(string? artist, string? title, CancellationToken ct = default);
    /// <summary>Takes back the user's last save of tags.</summary>
    Task<TagsSaveResultDto> UndoTags(CancellationToken ct = default);
    /// <summary>Where the album's cover can be saved.</summary>
    Task<AlbumCoverDto> AlbumCover(Guid albumId, CancellationToken ct = default);
    /// <summary>A new cover for the whole album, or none. Undo is <see cref="UndoTags"/>.</summary>
    /// <param name="trackIds">"Save in Coral": only the tracks <paramref name="saveId"/>'s save could not write.</param>
    Task<TagsSaveResultDto> SaveAlbumCover(Guid albumId, byte[]? picture, CoverTarget saveTo, IReadOnlyList<Guid>? trackIds = null, string? saveId = null, CancellationToken ct = default);
    /// <summary>How far the user's save is ("38 of 200"), or null when none runs.</summary>
    Task<SaveProgressDto?> SaveProgress(CancellationToken ct = default);
    /// <summary>Where changes go and the recent templates; never cached.</summary>
    Task<TagEditorSettingsDto> TagEditorSettings(CancellationToken ct = default);
    Task SaveTagEditorSettings(TagEditorSettingsDto settings, CancellationToken ct = default);

    // Convert
    /// <summary>What naming the new files needs: the tracks' tags, their files' names, and the files next to them that fit the patterns ("*.jpg").</summary>
    Task<IReadOnlyList<ConvertTrackDto>> ConvertTracks(IReadOnlyList<Guid> trackIds, IReadOnlyList<string> otherFiles, CancellationToken ct = default);
    /// <summary>The server makes the track's new file and writes it to <paramref name="to"/>. What <paramref name="to"/> throws comes out as it is.</summary>
    Task ConvertTrack(Guid trackId, Services.ConvertPreset preset, Stream to, CancellationToken ct = default);
    /// <summary>A file next to the track, by its name.</summary>
    Task ConvertOtherFile(Guid trackId, string name, Stream to, CancellationToken ct = default);
    /// <summary>Whether this app's unfinished file is in the track's own folder.</summary>
    Task<bool> IsBesideTrack(Guid trackId, string part, CancellationToken ct = default);

    // Downloads
    /// <summary>Plans a download: the job lists each track with its signed link and size.</summary>
    Task<SyncJobDto> Sync(Services.DownloadScope scope, Guid id, string quality, CancellationToken ct = default);
    Task CancelSync(Guid jobId, CancellationToken ct = default);

    /// <summary>A server-relative path (artwork, stream links) made absolute against <see cref="Base"/>.</summary>
    Uri? Resolve(string? relative);
}

/// <summary>
/// Coral's REST API with the bearer token a native client gets from /api/Auth/login. A 401 is answered by one
/// refresh and a retry; a failed refresh calls <c>onSignedOut</c>. Every failure comes out as a
/// <see cref="CoralApiException"/>.
/// </summary>
public sealed class CoralApi : ICoralApi
{
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    private readonly HttpClient _http;
    /// <summary>
    /// For cover saves and Undo: they wait for other saves and write every file of an album. The server finishes them
    /// also when the app stops waiting, and the next save would then take the old pictures' only copy.
    /// </summary>
    private readonly HttpClient _slow;
    /// <summary>For Convert's files: the server answers when it has made one, however long that takes.</summary>
    private readonly HttpClient _files;
    private readonly Action<Tokens> _onTokens;
    private readonly Action _onSignedOut;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private Tokens _tokens;

    public Uri Base { get; }

    /// <summary>
    /// A bearer token for the playback hub, which signs in once per connection. A quick authorized call first
    /// refreshes it if it expired.
    /// </summary>
    public async Task<string?> HubToken()
    {
        try { await Me(); }
        catch (CoralApiException e) { Console.Error.WriteLine($"[Coral] hub token: {e.Message}"); }
        return _tokens.Access;
    }

    /// <summary>This computer: renames one of the user's devices (an empty name restores the system default).</summary>
    public Task RenameDevice(Guid deviceId, string? name, CancellationToken ct = default) =>
        Call<DeviceDto>(HttpMethod.Patch, $"api/devices/{deviceId}", new RenameDeviceRequest { Name = name }, ct);

    /// <summary>
    /// Offline: GET answers are kept in this folder, and served from it when the server can't be reached
    /// (null: no cache). Session checks, stream links and download jobs are never cached.
    /// </summary>
    private readonly string? _cache;
    /// <summary>Told when a cached answer stood in for the server.</summary>
    private readonly Action? _onServedFromCache;

    public CoralApi(Uri baseUri, Tokens tokens, Action<Tokens> onTokens, Action onSignedOut, HttpMessageHandler? handler = null,
        string? cache = null, Action? onServedFromCache = null)
    {
        _cache = cache;
        _onServedFromCache = onServedFromCache;
        Base = baseUri;
        _tokens = tokens;
        _onTokens = onTokens;
        _onSignedOut = onSignedOut;
        handler ??= NewHandler();
        _http = NewClient(baseUri, handler);
        _slow = NewClient(baseUri, handler);
        _slow.Timeout = TimeSpan.FromMinutes(10);
        _files = NewClient(baseUri, handler);
        _files.Timeout = Timeout.InfiniteTimeSpan;
    }

    /// <summary>A server that can't be reached fails as fast for every call.</summary>
    private static SocketsHttpHandler NewHandler() => new() { PooledConnectionLifetime = TimeSpan.FromMinutes(5), ConnectTimeout = TimeSpan.FromSeconds(15) };

    private static HttpClient NewClient(Uri baseUri, HttpMessageHandler? handler) =>
        new(handler ?? NewHandler(), disposeHandler: handler is null)
        {
            BaseAddress = baseUri,
            Timeout = TimeSpan.FromSeconds(15),
        };

    /// <summary>
    /// A server address as typed ("saturn", "100.80.166.36:5031", "https://coral.example.com") as a base URI,
    /// or null when it can't be one.
    /// </summary>
    public static Uri? Normalize(string? server)
    {
        var s = server?.Trim() ?? "";
        if (s.Length == 0 || s.Any(char.IsWhiteSpace)) return null;
        if (!s.Contains("://")) s = "http://" + s;
        s = s.TrimEnd('/');
        if (!Uri.TryCreate(s, UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https") || string.IsNullOrEmpty(uri.Host)) return null;
        return new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
    }

    /// <summary>Signs in as a native device; the server answers with a token pair instead of a cookie.</summary>
    public static async Task<LoginResponse> Login(Uri server, string username, string password, Guid? deviceId,
        HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        using var http = NewClient(server, handler);
        var status = await Send<AuthStatusResponse>(http, () => new HttpRequestMessage(HttpMethod.Get, "api/Auth/status"), ct);
        if (status.RequiresSetup)
            throw new CoralApiException(new ApiError { Error = NotSetUp }) { NeedsSetup = true };
        var body = new LoginRequest
        {
            Username = username,
            Password = password,
            DeviceId = deviceId,
            Device = ThisDevice(),
        };
        try
        {
            return await Send<LoginResponse>(http, () => new HttpRequestMessage(HttpMethod.Post, "api/Auth/login") { Content = JsonContent.Create(body, options: Json) }, ct);
        }
        catch (CoralApiException e) when (e.Unauthorized)
        {
            throw new CoralApiException(new ApiError { Error = "Username or password is incorrect" }, e.Status, e);
        }
    }

    /// <summary>The NeedsSetup error's line.</summary>
    public const string NotSetUp = "This server isn’t set up yet.";

    /// <summary>GET api/Auth/status: whether the server needs setup and allows local sign-in.</summary>
    public static async Task<AuthStatusResponse> Status(Uri server, HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        using var http = NewClient(server, handler);
        return await Send<AuthStatusResponse>(http, () => new HttpRequestMessage(HttpMethod.Get, "api/Auth/status"), ct);
    }

    /// <summary>
    /// Creates the first user (the admin) on a server that isn't set up, as a native device; the server answers with
    /// a token pair, as login does. 403 (Forbidden) once the server has a user; 400 for a name it refuses.
    /// </summary>
    public static async Task<LoginResponse> Register(Uri server, string username, string password, HttpMessageHandler? handler = null,
        CancellationToken ct = default)
    {
        using var http = NewClient(server, handler);
        var body = new RegisterRequest { Username = username, Password = password, Device = ThisDevice() };
        return await Send<LoginResponse>(http, () => new HttpRequestMessage(HttpMethod.Post, "api/Auth/register") { Content = JsonContent.Create(body, options: Json) }, ct);
    }

    /// <summary>
    /// Whether this server lets this computer sign in without a password (it's on the local network or Tailscale and
    /// the server allows it). False when the server can't be reached, answers an error or isn't set up.
    /// </summary>
    public static async Task<bool> LocalSignInAvailable(Uri server, HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        try
        {
            var status = await Status(server, handler, ct);
            return !status.RequiresSetup && status.LocalSignInAvailable;
        }
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] ask {server} about signing in: {e.Message}");
            return false;
        }
    }

    /// <summary>
    /// Signs in as the server's owner without a password, as a native device. 403 (Forbidden) when the server refuses
    /// it; a server that isn't set up throws the same <see cref="CoralApiException.NeedsSetup"/> error as <see cref="Login"/>.
    /// </summary>
    public static async Task<LoginResponse> LocalLogin(Uri server, Guid? deviceId, HttpMessageHandler? handler = null, CancellationToken ct = default)
    {
        using var http = NewClient(server, handler);
        var body = new LocalLoginRequest { DeviceId = deviceId, Device = ThisDevice() };
        try
        {
            return await Send<LoginResponse>(http, () => new HttpRequestMessage(HttpMethod.Post, "api/Auth/local") { Content = JsonContent.Create(body, options: Json) }, ct);
        }
        catch (CoralApiException e) when (e.Status is HttpStatusCode.Conflict)
        {
            throw new CoralApiException(new ApiError { Error = NotSetUp }, null, e) { NeedsSetup = true };
        }
    }

    internal static DeviceInfo ThisDevice() => new() { Name = DeviceName(), Type = DeviceType.Native, Os = CurrentOs() };

    /// <summary>
    /// The name people know this computer by: on macOS the Computer Name (System Settings › General › Sharing), not
    /// the network hostname; on Windows the device name as typed (MachineName is the upper-cased NetBIOS name).
    /// </summary>
    public static string DeviceName()
    {
        try
        {
            if (System.OperatingSystem.IsMacOS())
            {
                using var scutil = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("/usr/sbin/scutil", "--get ComputerName")
                {
                    RedirectStandardOutput = true,
                    UseShellExecute = false,
                })!;
                var name = scutil.StandardOutput.ReadToEnd().Trim();
                scutil.WaitForExit();
                if (scutil.ExitCode == 0 && name.Length > 0) return name;
            }
            else if (System.OperatingSystem.IsWindows())
            {
                return System.Net.Dns.GetHostName();
            }
        }
        catch (Exception e) when (e is System.ComponentModel.Win32Exception or System.Net.Sockets.SocketException)
        {
            // Fall back to the machine name below.
            Console.Error.WriteLine($"[Coral] this computer's name: {e.Message}");
        }
        return Environment.MachineName;
    }

    internal static DeviceOs CurrentOs() =>
        System.OperatingSystem.IsMacOS() ? DeviceOs.MacOS : System.OperatingSystem.IsWindows() ? DeviceOs.Windows : DeviceOs.Linux;

    public Uri? Resolve(string? relative) =>
        string.IsNullOrEmpty(relative) ? null : Uri.TryCreate(Base, relative, out var u) ? u : null;

    // MARK: Endpoints

    public Task<IReadOnlyList<SimpleAlbumDto>> RecentlyAddedAlbums(CancellationToken ct = default) =>
        Get<IReadOnlyList<SimpleAlbumDto>>("api/albums/recently-added", ct);

    public Task<IReadOnlyList<RecentlyPlayedDto>> RecentlyPlayed(int limit, CancellationToken ct = default) =>
        Get<IReadOnlyList<RecentlyPlayedDto>>($"api/history/recent?limit={limit}", ct);

    public Task<IReadOnlyList<AlbumRecommendationDto>> AlbumRecommendations(int limit, CancellationToken ct = default) =>
        Get<IReadOnlyList<AlbumRecommendationDto>>($"api/history/recommendations/albums?limit={limit}", ct);

    public Task<IReadOnlyList<SimpleAlbumDto>> MostPlayedAlbums(int limit, CancellationToken ct = default) =>
        Get<IReadOnlyList<SimpleAlbumDto>>($"api/history/albums/most-played?limit={limit}", ct);

    public Task<SimpleAlbumDtoPaginatedQuery> Albums(int limit, int offset, CancellationToken ct = default) =>
        Get<SimpleAlbumDtoPaginatedQuery>($"api/albums?limit={limit}&offset={offset}", ct);

    public Task<AlbumDto> Album(Guid id, CancellationToken ct = default) => Get<AlbumDto>($"api/albums/{id}", ct);

    public Task<IReadOnlyList<AlbumRecommendationDto>> RecommendationsForAlbum(Guid id, CancellationToken ct = default) =>
        Get<IReadOnlyList<AlbumRecommendationDto>>($"api/albums/{id}/recommendations", ct);

    public Task<ArtistDto> Artist(Guid id, CancellationToken ct = default) => Get<ArtistDto>($"api/artists/{id}", ct);
    public Task<AlbumDtoPaginatedQuery> Discography(Guid id, int offset, int limit, CancellationToken ct = default) =>
        Get<AlbumDtoPaginatedQuery>($"api/artists/{id}/discography?offset={offset}&limit={limit}", ct);

    public Task<PlayedTrackDtoPaginatedQuery> MostPlayedArtistTracks(Guid id, int limit, CancellationToken ct = default) =>
        Get<PlayedTrackDtoPaginatedQuery>($"api/history/artists/{id}/tracks?limit={limit}", ct);

    public Task<IReadOnlyList<PlaylistSummaryDto>> Playlists(CancellationToken ct = default) =>
        Get<IReadOnlyList<PlaylistSummaryDto>>("api/playlists", ct);

    public Task<FavoritesSummaryDto> FavoritesSummary(CancellationToken ct = default) =>
        Get<FavoritesSummaryDto>("api/favorites/summary", ct);

    public Task<PlaylistDto> Playlist(Guid id, CancellationToken ct = default) => Get<PlaylistDto>($"api/playlists/{id}", ct);

    public Task<PlaylistDto> FavoriteTracks(CancellationToken ct = default) => Get<PlaylistDto>("api/favorites/tracks", ct);

    public Task<IReadOnlyList<SimpleAlbumDto>> FavoriteAlbums(CancellationToken ct = default) =>
        Get<IReadOnlyList<SimpleAlbumDto>>("api/favorites/albums", ct);

    public Task<IReadOnlyList<ArtistListItemDto>> FavoriteArtists(CancellationToken ct = default) =>
        Get<IReadOnlyList<ArtistListItemDto>>("api/favorites/artists", ct);

    public Task<IReadOnlyList<SimpleAlbumDto>> AllAlbums(CancellationToken ct = default) =>
        Get<IReadOnlyList<SimpleAlbumDto>>("api/albums/all", ct);

    public Task<ArtistListItemDtoPaginatedQuery> Artists(int limit, int offset, CancellationToken ct = default) =>
        Get<ArtistListItemDtoPaginatedQuery>($"api/artists?limit={limit}&offset={offset}", ct);

    public Task<IReadOnlyList<TrackDto>> AllTracks(CancellationToken ct = default) => Get<IReadOnlyList<TrackDto>>("api/tracks", ct);

    public Task<IReadOnlyList<SimpleTrackDto>> ReadTracks(IReadOnlyList<Guid> trackIds, CancellationToken ct = default) =>
        Call<IReadOnlyList<SimpleTrackDto>>(HttpMethod.Post, "api/tracks/read", new TrackIdsRequestDto { TrackIds = trackIds }, ct);

    public Task<TrackPageDto> TrackPage(TrackSort sort, string find, int offset, int limit, CancellationToken ct = default, ViewModels.TrackMix? mix = null) =>
        Get<TrackPageDto>($"api/tracks/page?sort={sort}&find={Uri.EscapeDataString(find)}&offset={offset}&limit={limit}{Filter(mix)}", ct);

    public Task<IReadOnlyList<Guid>> TrackIds(TrackSort sort, string find, int offset, int count, CancellationToken ct = default, ViewModels.TrackMix? mix = null) =>
        Get<IReadOnlyList<Guid>>($"api/tracks/ids?sort={sort}&find={Uri.EscapeDataString(find)}&offset={offset}&count={count}{Filter(mix)}", ct);

    public Task<IReadOnlyList<SimpleTrackDto>> Shuffle(string find, int limit, CancellationToken ct = default, ViewModels.TrackMix? mix = null) =>
        Get<IReadOnlyList<SimpleTrackDto>>($"api/tracks/shuffle?find={Uri.EscapeDataString(find)}&limit={limit}{Filter(mix)}", ct);

    /// <summary>The Tracks list's filter as query parameters, the numbers with a point in every language.</summary>
    private static string Filter(ViewModels.TrackMix? mix) => mix is null ? "" :
        string.Concat(mix.Keys.Select(k => $"&keys={k}"))
        + (mix.From is { } from ? FormattableString.Invariant($"&bpmFrom={from}") : "")
        + (mix.To is { } to ? FormattableString.Invariant($"&bpmTo={to}") : "")
        + (mix.Seed is { } seed ? $"&seed={seed.Id}" : "");

    public async Task<SearchResult> Search(string query, SearchType type, int limit, CancellationToken ct = default) =>
        (await Get<SearchResultPaginatedCustomData>($"api/search?query={Uri.EscapeDataString(query)}&type={type}&limit={limit}", ct)).Data;

    public async Task<SearchResult> SearchPage(string query, SearchType type, int offset, int limit, CancellationToken ct = default) =>
        (await Get<SearchResultPaginatedCustomData>($"api/search?query={Uri.EscapeDataString(query)}&type={type}&limit={limit}&offset={offset}", ct)).Data;

    public Task<IReadOnlyList<SimpleTrackDto>> RecommendationsForTrack(Guid id, CancellationToken ct = default) =>
        Get<IReadOnlyList<SimpleTrackDto>>($"api/tracks/{id}/recommendations", ct);

    public Task<IReadOnlyList<SimpleTrackDto>> RecommendationsForPlaylist(Guid id, CancellationToken ct = default) =>
        Get<IReadOnlyList<SimpleTrackDto>>($"api/playlists/{id}/recommendations?limit=1000", ct);

    public Task<IReadOnlyList<SimpleTrackDto>> RadioForTrack(Guid id, CancellationToken ct = default) =>
        Get<IReadOnlyList<SimpleTrackDto>>($"api/tracks/{id}/radio", ct);

    public Task<TrackFileDto> TrackFile(Guid id, CancellationToken ct = default) =>
        Get<TrackFileDto>($"api/tracks/{id}/file", ct);

    public Task<TrackFileInfoDto> TrackFileInfo(Guid id, CancellationToken ct = default) =>
        Get<TrackFileInfoDto>($"api/tracks/{id}/file-info", ct);

    public Task<IReadOnlyList<ExcludedTrackDto>> ExcludedTracks(CancellationToken ct = default) =>
        Get<IReadOnlyList<ExcludedTrackDto>>("api/recommendations/excluded-tracks", ct);

    public Task ExcludeTrack(Guid trackId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Put, $"api/recommendations/excluded-tracks/{trackId}"), ct);

    public Task<MixListDto> Mixes(CancellationToken ct = default) => Get<MixListDto>("api/mixes", ct);

    public async Task<IReadOnlyList<TrackDto>> MixTracks(CancellationToken ct = default)
    {
        List<TrackDto> all = [];
        while (true)
        {
            var page = await Get<MixPageDto>($"api/mixes/tracks?offset={all.Count}&limit=600", ct);
            all.AddRange(page.Tracks);
            if (page.Tracks.Count == 0 || all.Count >= page.Total) return all;
        }
    }

    public Task MarkMixes(IReadOnlyList<Guid> trackIds, bool isMix, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Put, "api/mixes/tracks")
        {
            Content = JsonContent.Create(new MixMarkDto { TrackIds = trackIds, IsMix = isMix }, options: Json),
        }, ct);

    public Task<MixDto> Mix(Guid trackId, CancellationToken ct = default) => Get<MixDto>($"api/mixes/{trackId}", ct);

    public Task MakeTracklists(IReadOnlyList<Guid> trackIds, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/mixes") { Content = JsonContent.Create(trackIds, options: Json) }, ct);

    public Task FindTracksAgain(Guid trackId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, $"api/mixes/{trackId}/find"), ct);

    public Task<MixDto> SaveTunes(Guid trackId, MixTunesUpdateDto update, CancellationToken ct = default) =>
        Authorized(() => new HttpRequestMessage(HttpMethod.Put, $"api/mixes/{trackId}/tunes") { Content = JsonContent.Create(update, options: Json) },
            r => Read<MixDto>(r, ct), ct);

    public Task<MixImportDto> ReadTracklist(Guid trackId, string text, CancellationToken ct = default) =>
        Authorized(() => new HttpRequestMessage(HttpMethod.Post, $"api/mixes/{trackId}/import")
        {
            Content = JsonContent.Create(new MixTextDto { Text = text }, options: Json),
        }, r => Read<MixImportDto>(r, ct), ct);

    public async Task<string> TracklistText(Guid trackId, CancellationToken ct = default) =>
        (await Get<MixTextDto>($"api/mixes/{trackId}/text", ct)).Text ?? "";

    public Task RemoveTracklist(Guid trackId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, $"api/mixes/{trackId}"), ct);

    public Task OfferTracklist(Guid trackId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, $"api/mixes/{trackId}/offer"), ct);

    public Task IncludeTrack(Guid trackId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, $"api/recommendations/excluded-tracks/{trackId}"), ct);

    public Task<StreamDto> Stream(Guid trackId, string delivery, string quality, int start = 0, CancellationToken ct = default) =>
        Get<StreamDto>($"api/stream/tracks/{trackId}?delivery={Uri.EscapeDataString(delivery)}&quality={Uri.EscapeDataString(quality)}" +
            (start > 0 ? $"&start={start}" : ""), ct);

    public Task<string> StreamPlaylist(Uri stream, CancellationToken ct = default) =>
        Authorized(() => new HttpRequestMessage(HttpMethod.Get, stream), r => r.Content.ReadAsStringAsync(ct), ct);

    public Task LogPlay(LogPlayRequest play, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/history/plays")
        {
            Content = JsonContent.Create(play, options: Json),
        }, ct);

    public Task UpdatePlay(Guid playId, int listenedSeconds, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Put, $"api/history/plays/{playId}")
        {
            Content = JsonContent.Create(new UpdatePlayRequest { ListenedSeconds = listenedSeconds }, options: Json),
        }, ct);

    public Task SetFavoriteTrack(Guid trackId, bool favorite, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(favorite ? HttpMethod.Post : HttpMethod.Delete, $"api/favorites/tracks/{trackId}"), ct);

    public Task SetFavoriteAlbum(Guid albumId, bool favorite, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(favorite ? HttpMethod.Post : HttpMethod.Delete, $"api/favorites/albums/{albumId}"), ct);

    public Task SetFavoriteArtist(Guid artistId, bool favorite, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(favorite ? HttpMethod.Post : HttpMethod.Delete, $"api/favorites/artists/{artistId}"), ct);

    public Task<UserDto> Me(CancellationToken ct = default) => Get<UserDto>("api/Auth/me", ct);

    public Task<PlaylistDto> CreatePlaylist(string name, IReadOnlyList<Guid>? trackIds, CancellationToken ct = default) =>
        Call<PlaylistDto>(HttpMethod.Post, "api/playlists", new CreatePlaylistRequest { Name = name, TrackIds = trackIds }, ct);

    public Task<PlaylistDto> AddToPlaylist(Guid playlistId, IReadOnlyList<Guid> trackIds, CancellationToken ct = default, int? position = null) =>
        Call<PlaylistDto>(HttpMethod.Post, $"api/playlists/{playlistId}/tracks", new AddPlaylistTracksRequest { TrackIds = trackIds, Position = position }, ct);

    public Task<PlaylistDto> RemoveFromPlaylist(Guid playlistId, Guid playlistTrackId, CancellationToken ct = default) =>
        Call<PlaylistDto>(HttpMethod.Delete, $"api/playlists/{playlistId}/tracks/{playlistTrackId}", null, ct);

    public Task<PlaylistDto> MovePlaylistTrack(Guid playlistId, Guid playlistTrackId, int position, CancellationToken ct = default) =>
        Call<PlaylistDto>(HttpMethod.Put, $"api/playlists/{playlistId}/tracks/{playlistTrackId}/position", new SetPlaylistTrackPositionRequest { Position = position }, ct);

    public Task<PlaylistDto> RenamePlaylist(Guid playlistId, string name, CancellationToken ct = default) =>
        Call<PlaylistDto>(HttpMethod.Patch, $"api/playlists/{playlistId}", new UpdatePlaylistRequest { Name = name }, ct);

    public Task DeletePlaylist(Guid playlistId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, $"api/playlists/{playlistId}"), ct);

    public Task<IReadOnlyList<DeviceDto>> Devices(CancellationToken ct = default) => Get<IReadOnlyList<DeviceDto>>("api/Devices", ct);

    public Task SignOutDevice(Guid deviceId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, $"api/Devices/{deviceId}"), ct);

    public Task SignOutOtherDevices(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/Devices/sign-out-others"), ct);

    public Task ChangePassword(string current, string fresh, CancellationToken ct = default) =>
        Send(() => Request(HttpMethod.Post, "api/Auth/changePassword", new ChangePasswordRequest { CurrentPassword = current, NewPassword = fresh }), ct);

    public Task<SyncJobDto> Sync(Services.DownloadScope scope, Guid id, string quality, CancellationToken ct = default)
    {
        var kind = scope switch
        {
            Services.DownloadScope.Album => "albums",
            Services.DownloadScope.Artist => "artists",
            Services.DownloadScope.Playlist => "playlists",
            _ => "tracks",
        };
        return Call<SyncJobDto>(HttpMethod.Post, $"api/downloads/{kind}/{id}?quality={Uri.EscapeDataString(quality)}", null, ct);
    }

    public Task CancelSync(Guid jobId, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, $"api/downloads/jobs/{jobId}"), ct);

    public Task Logout(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/Auth/logout"), ct);

    public Task<IReadOnlyList<MusicFolderDto>> MusicFolders(CancellationToken ct = default) =>
        Get<IReadOnlyList<MusicFolderDto>>("api/music-folders", ct);

    public Task<MusicFoldersAddedDto> AddMusicFolders(AddMusicFoldersRequest request, CancellationToken ct = default) =>
        Call<MusicFoldersAddedDto>(HttpMethod.Post, "api/music-folders/batch", request, ct);

    public Task<FolderRemoval> CountRemoval(Guid id, CancellationToken ct = default) =>
        Get<FolderRemoval>($"api/music-folders/{id}/removal", ct);

    public Task RemoveMusicFolder(Guid id, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, $"api/music-folders/{id}"), ct);

    public Task<MusicFolderDto> ChangeMusicFolder(Guid id, AlbumsWithoutName albumsWithoutName, CancellationToken ct = default) =>
        Call<MusicFolderDto>(HttpMethod.Patch, $"api/music-folders/{id}", new ChangeMusicFolderRequest { AlbumsWithoutName = albumsWithoutName }, ct);

    public Task<FolderCount> CountMusic(string path, CancellationToken ct = default) =>
        Get<FolderCount>($"api/music-folders/count?path={Uri.EscapeDataString(path)}", ct);

    public Task<IReadOnlyList<string>> RootDirectories(CancellationToken ct = default) =>
        Get<IReadOnlyList<string>>("api/Onboarding/root-directories", ct);

    public Task<IReadOnlyList<string>> ListDirectories(string path, CancellationToken ct = default) =>
        Get<IReadOnlyList<string>>($"api/Onboarding/list-directories?path={Uri.EscapeDataString(path)}", ct);

    public Task ScanAll(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/scan"), ct);

    public Task<SoundAnalysisStatusDto> SoundAnalysis(CancellationToken ct = default) =>
        Get<SoundAnalysisStatusDto>("api/sound-analysis", ct);

    public Task<LastFmDto> LastFm(CancellationToken ct = default) => Get<LastFmDto>("api/integrations/lastfm", ct);

    public Task<LastFmConnectDto> ConnectLastFm(CancellationToken ct = default) =>
        Call<LastFmConnectDto>(HttpMethod.Post, "api/integrations/lastfm/connect", null, ct);

    public Task DisconnectLastFm(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, "api/integrations/lastfm"), ct);

    public Task AnswerLastFmOffer(bool send, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/integrations/lastfm/recent-plays")
        {
            Content = JsonContent.Create(new LastFmRecentPlaysRequest { Send = send }, options: Json),
        }, ct);

    public Task<GpuStatusDto> Gpu(CancellationToken ct = default) => Get<GpuStatusDto>("api/gpu", ct);

    public async Task<GpuStatusDto?> ProbeGpu(CancellationToken ct = default)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wait.CancelAfter(TimeSpan.FromSeconds(5));
        try
        {
            return await Call<GpuStatusDto>(HttpMethod.Get, "api/gpu", null, wait.Token);
        }
        // Any answer but OK, as on web: unreachable, a proxy's 502 or 404 in front of a stopped server, a 401 while
        // it comes up.
        catch (CoralApiException e)
        {
            Console.Error.WriteLine($"[Coral] gpu probe: {e.Message}");
            return null;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return null;
        }
    }

    public Task StartGpuDownload(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/gpu/download"), ct);

    public Task CancelGpuDownload(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/gpu/cancel"), ct);

    public Task RemoveGpuFiles(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, "api/gpu"), ct);

    public Task DeclineGpuOffer(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/gpu/offer/decline"), ct);

    public Task RestartServer(CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Post, "api/gpu/restart"), ct);

    public Task<SystemInfoDto> SystemInfo(CancellationToken ct = default) => Get<SystemInfoDto>("api/Onboarding/system-info", ct);

    public Task<ServerVersionDto> ServerVersion(CancellationToken ct = default) =>
        Get<ServerVersionDto>("api/version", ct);

    public Task SetSoundAnalysisConcurrency(int instances, CancellationToken ct = default) =>
        Send(() => Request(HttpMethod.Put, "api/sound-analysis/concurrency", new SetSoundAnalysisConcurrencyRequest { MaxConcurrentInstances = instances }), ct);

    // Artist names (backend 8e195c3).
    public async Task<ArtistNames> ArtistNames(CancellationToken ct = default)
    {
        var suggestions = Get<ArtistNameSuggestionsDto>("api/artists/name-suggestions", ct);
        var rules = Get<IReadOnlyList<ArtistNameRuleDto>>("api/artists/merges", ct);
        await Task.WhenAll(suggestions, rules);
        // The dialog names the artists who keep their solo tracks; a server that sends only ids gets asked for each.
        var names = suggestions.Result.CreditedTogether.SelectMany(c => c.Artists ?? []).DistinctBy(a => a.Id).ToDictionary(a => a.Id, a => a.Name);
        var missing = suggestions.Result.CreditedTogether.SelectMany(c => c.ArtistIds).Distinct().Where(id => !names.ContainsKey(id)).ToList();
        foreach (var a in await Task.WhenAll(missing.Select(id => Artist(id, ct)))) names[a.Id] = a.Name;
        return new ArtistNames(
            suggestions.Result.Spellings.Select(g => new SpellingSuggestion(g.Id, g.Artists.Select(NamedArtist.From).ToList(), g.ReleaseCount)).ToList(),
            suggestions.Result.CreditedTogether.Select(c => new TogetherSuggestion(c.Id, c.Name, c.SharedTrackCount,
                c.ArtistIds.Select(id => new NamedArtist(id, names.GetValueOrDefault(id, ""), 0)).Where(a => a.Name.Length > 0).ToList(),
                c.OtherSpelling is { } o ? NamedArtist.From(o) : null)).ToList(),
            rules.Result.Select(r => new ArtistNameRule(r.Id,
                r.Kind switch { "Merge" => ArtistNameRuleKind.Merge, "KeptApart" => ArtistNameRuleKind.KeptApart, _ => ArtistNameRuleKind.NeverSplit },
                r.Name, r.MergedNames, r.CreatedAt)).ToList());
    }

    public Task<AnalysisQueuedDto> AnalyseTrack(Guid trackId, CancellationToken ct = default) =>
        Call<AnalysisQueuedDto>(HttpMethod.Post, $"api/tracks/{trackId}/analyse", null, ct);

    public Task<AnalysisQueuedDto> AnalyseAlbum(Guid albumId, CancellationToken ct = default) =>
        Call<AnalysisQueuedDto>(HttpMethod.Post, $"api/albums/{albumId}/analyse", null, ct);

    public async Task<Guid> KeepApart(string suggestion, CancellationToken ct = default) =>
        (await Call<KeepApartResultDto>(HttpMethod.Post, "api/artists/duplicates/keep-apart", new { id = suggestion }, ct)).RuleId;

    public Task<MergePreviewDto> MergePreview(Guid keep, IReadOnlyList<Guid> others, CancellationToken ct = default) =>
        Call<MergePreviewDto>(HttpMethod.Post, "api/artists/merge/preview", new { keepId = keep, mergeIds = others }, ct);

    public async Task<Guid> MergeArtists(Guid keep, IReadOnlyList<Guid> others, CancellationToken ct = default) =>
        (await Call<MergeArtistsResultDto>(HttpMethod.Post, "api/artists/merge", new { keepId = keep, mergeIds = others }, ct)).MergeId;

    public async Task<Guid> MakeOneArtist(string name, IReadOnlyList<Guid> alsoMerge, CancellationToken ct = default) =>
        (await Call<NeverSplitResultDto>(HttpMethod.Post, "api/artists/no-split", new { name, mergeIds = alsoMerge }, ct)).RuleId;

    public Task RemoveArtistNameRule(ArtistNameRuleKind kind, Guid rule, CancellationToken ct = default) =>
        Send(() => new HttpRequestMessage(HttpMethod.Delete, kind switch
        {
            ArtistNameRuleKind.Merge => $"api/artists/merges/{rule}",
            ArtistNameRuleKind.KeptApart => $"api/artists/duplicates/keep-apart/{rule}",
            _ => $"api/artists/no-split/{rule}",
        }), ct);

    public async Task<IReadOnlyList<ArtistListItemDto>> SearchArtists(string query, int limit, CancellationToken ct = default) =>
        (await Get<ArtistListItemDtoPaginatedQuery>($"api/artists?search={Uri.EscapeDataString(query)}&limit={limit}", ct)).Data;

    // MARK: Convert

    public Task<IReadOnlyList<ConvertTrackDto>> ConvertTracks(IReadOnlyList<Guid> trackIds, IReadOnlyList<string> otherFiles, CancellationToken ct = default) =>
        // Every file's tags are read: a long playlist on a slow drive takes a while
        Authorized(() => Request(HttpMethod.Post, "api/convert/tracks", new ConvertTracksRequestDto { TrackIds = trackIds, OtherFiles = otherFiles }),
            r => Read<IReadOnlyList<ConvertTrackDto>>(r, ct), ct, _slow);

    public Task ConvertTrack(Guid trackId, Services.ConvertPreset p, Stream to, CancellationToken ct = default) =>
        Fetch($"api/convert/tracks/{trackId}/file?format={p.Format}{(p.Vbr is { } vbr ? $"&vbr={vbr}" : "")}{(p.Bitrate is { } kbps ? $"&bitrate={kbps}" : "")}" +
            $"{(p.Bits is { } bits ? $"&bits={bits}" : "")}&copyLossy={p.CopyLossy}&tags={p.Tags}&cover={p.Cover}&id3={p.Id3}", to, ct);

    public Task ConvertOtherFile(Guid trackId, string name, Stream to, CancellationToken ct = default) =>
        Fetch($"api/convert/tracks/{trackId}/other/{Uri.EscapeDataString(name)}", to, ct);

    public Task<bool> IsBesideTrack(Guid trackId, string part, CancellationToken ct = default) =>
        Call<bool>(HttpMethod.Get, $"api/convert/tracks/{trackId}/beside/{part}", null, ct);

    /// <summary>A file's bytes, as they come. A connection that ends early is the server's failure, never the disk's.</summary>
    private Task Fetch(string path, Stream to, CancellationToken ct) => Authorized(() => new HttpRequestMessage(HttpMethod.Get, path), async response =>
    {
        await using var body = await response.Content.ReadAsStreamAsync(ct);
        var buffer = new byte[81920];
        while (true)
        {
            int n;
            try
            {
                n = await body.ReadAsync(buffer, ct);
            }
            catch (Exception e) when (e is IOException or HttpRequestException)
            {
                throw CoralApiException.UnreachableServer(e);
            }
            if (n == 0) return true;
            await to.WriteAsync(buffer.AsMemory(0, n), ct);
        }
    }, ct, _files, HttpCompletionOption.ResponseHeadersRead);

    // MARK: Tag editor

    public Task<IReadOnlyList<TrackTagsDto>> ReadTags(IReadOnlyList<Guid> trackIds, CancellationToken ct = default) =>
        Call<IReadOnlyList<TrackTagsDto>>(HttpMethod.Post, "api/tracks/tags/read", new TrackIdsRequestDto { TrackIds = trackIds }, ct);

    public Task<TagsSaveResultDto> SaveTags(IReadOnlyList<TrackTagsChangeDto> changes, SaveTarget saveTo, CancellationToken ct = default, bool remember = true) =>
        Call<TagsSaveResultDto>(HttpMethod.Patch, "api/tracks/tags", new TagsBatchSaveDto { Tracks = changes, SaveTo = saveTo, Remember = remember }, ct);

    public Task<IReadOnlyList<CreditDto>> PreviewCredits(string? artist, string? title, CancellationToken ct = default) =>
        Call<IReadOnlyList<CreditDto>>(HttpMethod.Post, "api/tracks/tags/credits/preview", new CreditsRequestDto { Artist = artist, Title = title }, ct);

    public Task<NamesCheckDto> CheckNames(IReadOnlyList<TrackNameDto> names, CancellationToken ct = default) =>
        Call<NamesCheckDto>(HttpMethod.Post, "api/tracks/names/check", new TrackNamesDto { Tracks = names }, ct);

    public Task<TagsSaveResultDto> RenameFiles(IReadOnlyList<TrackNameDto> names, CancellationToken ct = default) =>
        Authorized(() => Request(HttpMethod.Patch, "api/tracks/names", new TrackNamesDto { Tracks = names }), r => Read<TagsSaveResultDto>(r, ct), ct, _slow);

    public Task<TagsSaveResultDto> UndoTags(CancellationToken ct = default) =>
        Authorized(() => Request(HttpMethod.Post, "api/tracks/tags/undo", null), r => Read<TagsSaveResultDto>(r, ct), ct, _slow);

    public Task<AlbumCoverDto> AlbumCover(Guid albumId, CancellationToken ct = default) => Get<AlbumCoverDto>($"api/albums/{albumId}/cover", ct);

    public Task<TagsSaveResultDto> SaveAlbumCover(Guid albumId, byte[]? picture, CoverTarget saveTo, IReadOnlyList<Guid>? trackIds = null, string? saveId = null,
        CancellationToken ct = default) =>
        Authorized(() =>
        {
            var form = new MultipartFormDataContent { { new StringContent(saveTo.ToString()), "SaveTo" } };
            if (picture is not null) form.Add(new ByteArrayContent(picture), "Picture", "cover");
            foreach (var id in trackIds ?? []) form.Add(new StringContent(id.ToString()), "TrackIds");
            if (saveId is not null) form.Add(new StringContent(saveId), "SaveId");
            return new HttpRequestMessage(HttpMethod.Put, $"api/albums/{albumId}/cover") { Content = form };
        }, r => Read<TagsSaveResultDto>(r, ct), ct, _slow);

    public Task<SaveProgressDto?> SaveProgress(CancellationToken ct = default) =>
        Authorized(() => new HttpRequestMessage(HttpMethod.Get, "api/tracks/tags/progress"),
            async r => r.StatusCode == System.Net.HttpStatusCode.NoContent ? null : await Read<SaveProgressDto?>(r, ct), ct);

    public Task<TagEditorSettingsDto> TagEditorSettings(CancellationToken ct = default) =>
        Call<TagEditorSettingsDto>(HttpMethod.Get, "api/tracks/tags/settings", null, ct);

    public Task SaveTagEditorSettings(TagEditorSettingsDto settings, CancellationToken ct = default) =>
        Send(() => Request(HttpMethod.Put, "api/tracks/tags/settings", settings), ct);

    // MARK: Plumbing

    private async Task<T> Get<T>(string path, CancellationToken ct)
    {
        if (CacheFile(path) is not { } file)
            return await Authorized(() => new HttpRequestMessage(HttpMethod.Get, path), r => Read<T>(r, ct), ct);
        string text;
        try
        {
            text = await Authorized(() => new HttpRequestMessage(HttpMethod.Get, path), r => r.Content.ReadAsStringAsync(ct), ct);
            try
            {
                Directory.CreateDirectory(_cache!);
                await File.WriteAllTextAsync(file, text, ct);
            }
            catch (IOException e)
            {
                Console.Error.WriteLine($"[Coral] couldn't cache {path}: {e.Message}");
            }
        }
        catch (CoralApiException e) when (e.Unreachable && File.Exists(file))
        {
            Console.Error.WriteLine($"[Coral] {path} from the saved answer: {e.Message}");
            text = await File.ReadAllTextAsync(file, ct);
            _onServedFromCache?.Invoke();
        }
        try
        {
            return JsonSerializer.Deserialize<T>(text, Json)!;
        }
        catch (JsonException e)
        {
            Console.Error.WriteLine($"[Coral] {path}: {e.Message}");
            throw new CoralApiException(new ApiError { Error = "Coral couldn’t read the server’s answer. Update the app and the server." }, HttpStatusCode.OK, e);
        }
    }

    /// <summary>
    /// Where a GET's answer is cached; null for calls that must reach the server (api/version: Settings › About reads
    /// "Offline" when the server can't be reached).
    /// </summary>
    private string? CacheFile(string path)
    {
        if (_cache is null || path.StartsWith("api/Auth", StringComparison.OrdinalIgnoreCase) || path.StartsWith("api/stream") ||
            path.StartsWith("api/downloads") || path.StartsWith("api/Devices") || path.StartsWith("api/sound-analysis") ||
            path.StartsWith("api/music-folders") || path.StartsWith("api/version") || path.StartsWith("api/gpu") || path.StartsWith("api/integrations") ||
            path.StartsWith("api/Onboarding", StringComparison.OrdinalIgnoreCase) ||
            // Random answers, and every Find text is a new address. Offline, the Tracks page uses the downloads.
            path.StartsWith("api/tracks/shuffle") || path.StartsWith("api/tracks/page") ||
            // Offline, a search shows its first page.
            path.StartsWith("api/search") && path.Contains("&offset="))
            return null;
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path)))[..32];
        return Path.Combine(_cache, hash + ".json");
    }

    private Task Send(Func<HttpRequestMessage> request, CancellationToken ct) =>
        Authorized(request, _ => Task.FromResult(true), ct);

    private Task<T> Call<T>(HttpMethod method, string path, object? body, CancellationToken ct) =>
        Authorized(() => Request(method, path, body), r => Read<T>(r, ct), ct);

    private static HttpRequestMessage Request(HttpMethod method, string path, object? body) =>
        new(method, path) { Content = body is null ? null : JsonContent.Create(body, body.GetType(), options: Json) };

    /// <summary>Sends with the bearer token; on 401, refreshes once and replays.</summary>
    private async Task<T> Authorized<T>(Func<HttpRequestMessage> request, Func<HttpResponseMessage, Task<T>> read, CancellationToken ct, HttpClient? http = null,
        HttpCompletionOption until = HttpCompletionOption.ResponseContentRead)
    {
        http ??= _http;
        var sent = _tokens.Access;
        using (var response = await SendRaw(http, Bearer(request(), sent), ct, until))
        {
            if (response.StatusCode != HttpStatusCode.Unauthorized)
                return await read(await EnsureSuccess(response, ct));
        }
        var fresh = await RefreshAfter(sent, ct);
        if (fresh is null)
        {
            _onSignedOut();
            throw new CoralApiException(new ApiError { Error = "Your session ended. Sign in again." }, HttpStatusCode.Unauthorized);
        }
        using var retry = await SendRaw(http, Bearer(request(), fresh), ct, until);
        if (retry.StatusCode == HttpStatusCode.Unauthorized) _onSignedOut();
        return await read(await EnsureSuccess(retry, ct));
    }

    private static HttpRequestMessage Bearer(HttpRequestMessage m, string token)
    {
        m.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return m;
    }

    /// <summary>One refresh at a time; a request that failed with an already-replaced token just uses the new one.</summary>
    private async Task<string?> RefreshAfter(string sent, CancellationToken ct)
    {
        await _refreshLock.WaitAsync(ct);
        try
        {
            if (_tokens.Access != sent) return _tokens.Access;
            if (_tokens.Refresh is not { } refresh) return null;
            try
            {
                var r = await Send<RefreshResponse>(_http, () => new HttpRequestMessage(HttpMethod.Post, "api/Auth/refresh")
                {
                    Content = JsonContent.Create(new RefreshRequest { RefreshToken = refresh }, options: Json),
                }, ct);
                _tokens = new Tokens(r.AccessToken, r.RefreshToken);
                _onTokens(_tokens);
                return _tokens.Access;
            }
            catch (CoralApiException e) when (!e.Unreachable)
            {
                Console.Error.WriteLine($"[Coral] refresh failed: {e.Message}");
                return null;
            }
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    private static async Task<T> Send<T>(HttpClient http, Func<HttpRequestMessage> request, CancellationToken ct)
    {
        using var response = await SendRaw(http, request(), ct);
        return await Read<T>(await EnsureSuccess(response, ct), ct);
    }

    private static async Task<HttpResponseMessage> SendRaw(HttpClient http, HttpRequestMessage request, CancellationToken ct,
        HttpCompletionOption until = HttpCompletionOption.ResponseContentRead)
    {
        try
        {
            return await http.SendAsync(request, until, ct);
        }
        catch (HttpRequestException e)
        {
            throw CoralApiException.UnreachableServer(e);
        }
        catch (TaskCanceledException e) when (!ct.IsCancellationRequested)
        {
            throw CoralApiException.UnreachableServer(e);
        }
        finally
        {
            request.Dispose();
        }
    }

    private static async Task<HttpResponseMessage> EnsureSuccess(HttpResponseMessage response, CancellationToken ct)
    {
        if (response.IsSuccessStatusCode) return response;
        var text = await response.Content.ReadAsStringAsync(ct);
        throw new CoralApiException(ErrorFrom(text, response.StatusCode), response.StatusCode) { FolderProblems = ProblemsFrom(text, response.StatusCode) };
    }

    /// <summary>The problems of the batch call's 400; null for every other answer.</summary>
    private static IReadOnlyList<FolderProblem>? ProblemsFrom(string body, HttpStatusCode status)
    {
        if (status != HttpStatusCode.BadRequest) return null;
        try
        {
            return JsonSerializer.Deserialize<FolderProblemListApiError>(body, Json)?.Data;
        }
        catch (JsonException)
        {
            // Not a failure: another call's 400, with no folder problems in it.
            return null;
        }
    }

    /// <summary>Most endpoints answer errors with ApiError ({"error": ...}); a few still send {"message": ...}.</summary>
    internal static ApiError ErrorFrom(string body, HttpStatusCode status)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            foreach (var key in new[] { "error", "message" })
                if (doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String)
                    return new ApiError { Error = v.GetString()! };
        }
        catch (JsonException e)
        {
            Console.Error.WriteLine($"[Coral] an error answer ({(int)status}) with no JSON: {e.Message}");
        }
        return new ApiError { Error = $"The server answered with an error ({(int)status})." };
    }

    private static async Task<T> Read<T>(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            return (await response.Content.ReadFromJsonAsync<T>(Json, ct))!;
        }
        catch (JsonException e)
        {
            Console.Error.WriteLine($"[Coral] {response.RequestMessage?.RequestUri?.AbsolutePath}: {e.Message}");
            throw new CoralApiException(new ApiError { Error = "Coral couldn’t read the server’s answer. Update the app and the server." }, response.StatusCode, e);
        }
    }
}
