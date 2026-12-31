using System.Runtime.CompilerServices;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Services;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// One row of a menu: an 18px icon and a 15px label, or a hairline separator. A row with
/// <see cref="Children"/> opens a submenu; <see cref="Mosaic"/> replaces the icon with a 24px playlist mosaic.
/// </summary>
public sealed record MenuEntry(string Label, string? Icon = null, Action? Pick = null)
{
    public bool Destructive { get; init; }
    /// <summary>The icon is filled: the heart of a favourite.</summary>
    public bool Filled { get; init; }
    public bool IsSeparator { get; init; }
    public IReadOnlyList<MenuEntry>? Children { get; init; }
    public IReadOnlyList<Uri>? Mosaic { get; init; }
    /// <summary>Sort menus: a checkmark column, ticked on the current order.</summary>
    public bool? Checked { get; init; }
    /// <summary>13px secondary text at the item's right edge (Go to album's album, an artist's role).</summary>
    public string? Detail { get; init; }
    /// <summary>A section label (13/18 secondary, not an item), e.g. "Artists".</summary>
    public bool IsHeader { get; init; }
    /// <summary>The menu is 272px wide so this label fits (default 248).</summary>
    public bool Wide { get; init; }
    /// <summary>Offline (same as iOS): greyed at .4 but still clickable, so the click can show why.</summary>
    public bool Greyed { get; init; }

    public static MenuEntry Separator { get; } = new("") { IsSeparator = true };
    public static MenuEntry Header(string label) => new(label) { IsHeader = true };
}

/// <summary>Where playback started, by name, and how to get back there.</summary>
/// <param name="Name">For the "Playing from …" tooltip; null shows none.</param>
public sealed record PlayingFrom(string? Name, Action Open);

/// <summary>What a ··· or a right-click is about.</summary>
public abstract record MenuTarget;

/// <param name="QueueId">Set on Queue page rows: the queue menu.</param>
/// <param name="PlaylistTrackId">Set on Playlist page rows: adds Remove from playlist.</param>
public sealed record TrackTarget(SimpleTrackDto Track, Guid? QueueId = null, Guid? PlaylistId = null, Guid? PlaylistTrackId = null) : MenuTarget;

public sealed record AlbumTarget(Guid Id, string Name, IReadOnlyList<SimpleArtistDto> Artists, ArtworkDto? Artwork, bool Favorited = false, AlbumType? Type = null) : MenuTarget;

public sealed record ArtistTarget(Guid Id, string Name, bool Favorited = false) : MenuTarget;

public sealed record PlaylistTarget(Guid Id, string Name) : MenuTarget;

/// <summary>Toast: a 48px glass pill above the player bar after Play next, Add to queue or Add to playlist.</summary>
public sealed partial class ToastViewModel(Uri? cover, string text, Func<Task>? undo)
{
    public Uri? Cover { get; } = cover;
    public string Text { get; } = text;
    public bool HasUndo => undo is not null;
    internal Func<Task>? UndoAction => undo;
    /// <summary>Offline toasts: the cloud-slash glyph in place of the cover, and a second line.</summary>
    public string? Icon { get; init; }
    public bool HasIcon => Icon is not null;
    public string? Detail { get; init; }
    /// <summary>The end of the first line that always shows (" isn’t downloaded"); only <see cref="Text"/> is shortened.</summary>
    public string Tail { get; init; } = "";
    public string Line => Text + Tail;
    public bool HasDetail => Detail is not null;
    /// <summary>The button when it isn't Undo ("Play here", "Show log"), and its action.</summary>
    public string? Pill { get; init; }
    public Action? PillAction { get; init; }
    public bool HasPill => Pill is not null;
    public bool HasAction => HasUndo || HasPill;
    /// <summary>Stays until acted on or taken away ("went offline"). Other toasts go by themselves (<see cref="ShellViewModel.Lifetime"/>).</summary>
    public bool Sticky { get; init; }
    /// <summary>
    /// With <see cref="Sticky"/>: goes when music plays on this computer. The Play on banners don't have it: the playback
    /// hub takes those away (<see cref="ShellViewModel.DismissBanner"/>).
    /// </summary>
    public bool UntilMusicPlays { get; init; }
    /// <summary>The can't-play banner: the button opens the Play on menu, and the banner stays while it's open.</summary>
    public bool OpensMenu { get; init; }
    /// <summary>A bar under the text, from 0 to 1 (a save that runs), or null.</summary>
    public double? Progress { get; init; }
    public bool HasProgress => Progress is not null;
}

/// <summary>A name in the album artist chooser (60px row: person tile, name 17, chevron).</summary>
public sealed partial class ChooserArtist(string name, Action open)
{
    public string Name { get; } = name;

    [RelayCommand]
    private void Open() => open();
}

/// <summary>Album artist chooser: a 400px dialog, "Artists".</summary>
public sealed class ArtistChooserViewModel(IReadOnlyList<ChooserArtist> artists)
{
    public IReadOnlyList<ChooserArtist> Artists { get; } = artists;
}

public sealed partial class ShellViewModel
{
    // MARK: Menus

    /// <summary>The menu for whatever a ··· or right-click came from, or null when it has none.</summary>
    public IReadOnlyList<MenuEntry>? MenuFor(object? source) => source switch
    {
        TrackRowViewModel r => RowMenu(r),
        TuneRowViewModel r => r.Menu(),
        MixPageViewModel { Mix: { } m } => MixMenu(m),
        CardViewModel { Target: { } t } => MenuFor(t),
        ListRowViewModel { Target: { } t } => MenuFor(t),
        ArtistCellViewModel { Id: { } id } c => ArtistMenu(new ArtistTarget(id, c.Name)),
        TrackTarget t => TrackMenu(t),
        AlbumTarget a => AlbumMenu(a),
        ArtistTarget a => ArtistMenu(a),
        PlaylistTarget p => PlaylistMenu(p),
        AlbumPageViewModel { Album: { } a } p => AlbumMenu(new AlbumTarget(a.Id, a.Name, a.Artists, a.Artworks, p.Favorited, a.Type)),
        ArtistPageViewModel p => ArtistMenu(new ArtistTarget(p.Id, p.Name, p.Favorited)),
        PlaylistPageViewModel p => PlaylistMenu(new PlaylistTarget(p.Id, p.Title)),
        Player { Current: { } q } => TrackMenu(new TrackTarget(q.Track)),
        NowPlayingViewModel when Player.Current is { } q => PlayerBarMenu(q.Track),
        _ => null,
    };

    /// <summary>
    /// Track: Play next, Add to queue, Start radio, Add to playlist ›, favourite, then Go to album / Go to artist; a queue row
    /// swaps Add to queue for Remove from queue at the end; a playlist row ends with Remove from playlist. Before those,
    /// Track details, Show in Explorer (music on this computer), for admins Edit tags and Analyse again, and Don’t recommend this track (or
    /// Recommend this track again).
    /// </summary>
    public IReadOnlyList<MenuEntry> TrackMenu(TrackTarget target)
    {
        var t = target.Track;
        var inQueue = target.QueueId is { } qid;
        var fav = IsFavourite(t.Id, t.Favorited);
        List<MenuEntry> menu =
        [
            new("Play next", Icons.PlayNext, () => QueueTracks([t], next: true, AlbumArt(t.Album.Id), inQueue ? target.QueueId : null)),
        ];
        if (!inQueue)
        {
            menu.Add(new("Add to queue", Icons.AddToQueue, () => QueueTracks([t], next: false, AlbumArt(t.Album.Id))));
            // Not on queue rows, as web's queueMenu. Offline it needs the server, so it greys (#120).
            menu.Add(new("Start radio", Icons.Radio, () => StartRadio(t).Forget()) { Greyed = Offline });
        }
        menu.Add(AddToPlaylistEntry([t]));
        if (HasDownloads) menu.Add(DownloadEntry(target));
        menu.Add(ConvertEntry(() => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([t])));
        menu.Add(new(fav ? "Remove from favourites" : "Add to favourites", Icons.Heart, () => SetFavourite(FavouriteKind.Track, t.Id, !fav).Forget()) { Filled = fav });
        menu.Add(MenuEntry.Separator);
        // Hidden on the album's own page, but a queue row (Queue page, Up next panel) always has it.
        if (inQueue || !(CurrentPage is AlbumPageViewModel page && page.Id == t.Album.Id))
            menu.Add(new("Go to album", Icons.GoToAlbum, () => OpenAlbum(t.Album.Id)));
        // The track's own artists, never Various Artists.
        var artists = t.Artists.Where(a => !a.IsVariousArtists()).ToList();
        var main = artists.Where(a => a.Role == ArtistRole.Main).ToList();
        if (artists.Count > 0) menu.Add(GoToArtist((main.Count > 0 ? main : artists.Take(1)).Select(a => new ArtistTarget(a.Id, a.Name)).ToList()));
        if (TracklistEntry(t) is { } tracklist) menu.Add(tracklist);
        if (menu[^1] == MenuEntry.Separator) menu.RemoveAt(menu.Count - 1); // neither Go to entry: no stray rule
        // A last group, before Remove from queue / Remove from playlist.
        menu.Add(MenuEntry.Separator);
        menu.Add(new("Track details", Icons.PianoKeys, () => ShowTrackDetails(t)));
        if (CanShowFiles) menu.Add(ShowFileEntry(t));
        if (EditTagsEntry(() => Task.FromResult<IReadOnlyList<SimpleTrackDto>>([t]), null, AlbumArt(t.Album.Id, "Original")) is { } edit) menu.Add(edit);
        if (CanAnalyse(t)) menu.Add(new("Analyse again", Icons.Waveform, () => AnalyseTrack(t).Forget()));
        if (MixesEntry(t) is { } mixes) menu.Add(mixes);
        menu.Add(MenuEntry.Separator);
        menu.Add(RecommendEntry(t));
        if (inQueue)
        {
            menu.Add(MenuEntry.Separator);
            menu.Add(new("Remove from queue", Icons.Trash, () => Player.Remove(target.QueueId!.Value)) { Destructive = true });
        }
        else if (target is { PlaylistId: { } pid, PlaylistTrackId: { } ptid })
        {
            menu.Add(MenuEntry.Separator);
            menu.Add(new("Remove from playlist", Icons.Trash, () => RemoveFromPlaylist(pid, ptid).Forget()) { Destructive = true });
        }
        return menu;
    }

    /// <summary>
    /// Player bar ···: Add to queue, Add to playlist ›, Download (another server only), then
    /// Go to album (its name as detail), favourite, Track details and Don’t recommend this track (it plays on), then an Artists header with each artist and their role. No Play
    /// next: the track is already playing.
    /// </summary>
    public IReadOnlyList<MenuEntry> PlayerBarMenu(SimpleTrackDto t)
    {
        var fav = Player.Current?.Track.Id == t.Id ? NowPlaying.Favorited : IsFavourite(t.Id, t.Favorited);
        List<MenuEntry> menu =
        [
            new("Add to queue", Icons.AddToQueue, () => QueueTracks([t], next: false, AlbumArt(t.Album.Id))),
            AddToPlaylistEntry([t]),
        ];
        if (HasDownloads) menu.Add(DownloadEntry(new TrackTarget(t)));
        menu.Add(MenuEntry.Separator);
        menu.Add(new("Go to album", Icons.GoToAlbum, () => OpenAlbum(t.Album.Id)) { Detail = t.Album.Name });
        if (TracklistEntry(t) is { } tracklist) menu.Add(tracklist);
        menu.Add(new(fav ? "Remove from favourites" : "Add to favourites", Icons.Heart, () => SetFavourite(FavouriteKind.Track, t.Id, !fav).Forget()) { Filled = fav });
        menu.Add(new("Track details", Icons.PianoKeys, () => ShowTrackDetails(t)));
        if (CanShowFiles) menu.Add(ShowFileEntry(t));
        menu.Add(RecommendEntry(t));
        if (t.Artists.Count == 0) return menu;
        menu.Add(MenuEntry.Separator);
        menu.Add(MenuEntry.Header("Artists"));
        // Main, then Featured (Guest), then Remixer.
        menu.AddRange(t.Artists.OrderBy(a => a.Role switch { ArtistRole.Main => 0, ArtistRole.Guest => 1, _ => 2 }).Select(a => new MenuEntry(a.Name, Icons.Person, () => OpenArtist(a.Id, a.Name)) { Detail = RoleName(a.Role) }));
        return menu;
    }

    public static string RoleName(ArtistRole role) => role switch
    {
        ArtistRole.Main => "Main",
        ArtistRole.Guest => "Featured",
        ArtistRole.Remixer => "Remixer",
        _ => "",
    };

    /// <summary>
    /// The page the player bar's title opens, and its name for the "Playing from …" tooltip. Null when playback
    /// started somewhere with no page (recommendations, the queue) or the place is gone (a deleted playlist); the title
    /// then opens the album and has no tooltip.
    /// </summary>
    public PlayingFrom? PlayingFromPlace() => Player.Context switch
    {
        { Kind: PlaybackContextKind.Album, Id: var id } when Player.Current?.Track.Album is { } a && a.Id == id =>
            new(a.Name, () => OpenAlbum(id)),
        { Kind: PlaybackContextKind.Playlist, Id: var id } when Playlists.FirstOrDefault(p => p.Playlist.Id == id) is { } p =>
            new(p.Name, () => OpenPlaylist(id, p.Name)),
        // An artist context that isn't one of the track's artists still opens, without a tooltip.
        { Kind: PlaybackContextKind.Artist, Id: var id, Name: { Length: > 0 } name } =>
            new(Player.Current?.Track.Artists.Any(a => a.Id == id) == true ? name : null, () => OpenArtist(id, name)),
        { Kind: PlaybackContextKind.Favourites } => new("Favourites", () => GoFavouritesCommand.Execute(null)),
        { Kind: PlaybackContextKind.Tracks } => new("Tracks", () => GoTracksCommand.Execute(null)),
        { Kind: PlaybackContextKind.Search, Name: { Length: > 0 } query } => new($"“{query}”", () => SearchText = query),
        // A radio has no page, so its title opens the playing track's album.
        { Kind: PlaybackContextKind.Radio, Name: { Length: > 0 } seed } when Player.Current?.Track.Album.Id is { } album =>
            new($"{seed} radio", () => OpenAlbum(album)),
        _ => null,
    };

    /// <summary>The title's click: where playback started, else the playing track's album.</summary>
    public void OpenPlayingFrom()
    {
        if (PlayingFromPlace() is { } place) place.Open();
        else if (Player.Current?.Track.Album.Id is { } album) OpenAlbum(album);
    }

    /// <summary>
    /// Album: Play next, Add to queue, Add to playlist ›, favourite, then Go to artist (a submenu with 2+), then Show in
    /// Explorer (music on this computer) and for admins Edit tags and Analyse again.
    /// </summary>
    public IReadOnlyList<MenuEntry> AlbumMenu(AlbumTarget a)
    {
        var cover = Art(a.Artwork) ?? AlbumArt(a.Id);
        var fav = IsFavourite(a.Id, a.Favorited);
        List<MenuEntry> menu =
        [
            new("Play next", Icons.PlayNext, () => QueueAlbum(a.Id, next: true, cover).Forget()),
            new("Add to queue", Icons.AddToQueue, () => QueueAlbum(a.Id, next: false, cover).Forget()),
            new("Add to playlist", Icons.AddToPlaylist) { Children = PlaylistChoices(async () => SortedAlbumTracks(await Api!.Album(a.Id))) },
            ..(HasDownloads ? [DownloadEntry(a)] : Array.Empty<MenuEntry>()),
            ConvertEntry(async () => SortedAlbumTracks(await Api!.Album(a.Id))),
            ..(BurnEntry(a.Name, ModelExtensions.IsCompilation(a.Type, a.Artists.Count) ? "Various Artists" : ModelExtensions.ArtistLine(a.Artists.Select(x => x.Name)), async () => SortedAlbumTracks(await Api!.Album(a.Id))) is { } burn ? [burn] : Array.Empty<MenuEntry>()),
            new(fav ? "Remove from favourites" : "Add to favourites", Icons.Heart, () => SetFavourite(FavouriteKind.Album, a.Id, !fav).Forget()) { Filled = fav },
        ];
        // The album's artists minus Various Artists; a compilation, or none left: no Go to
        // Artist and no separator (each track's own artist is in its track menu).
        var artists = a.Artists.Where(x => !x.IsVariousArtists()).ToList();
        if (artists.Count > 0 && !ModelExtensions.IsCompilation(a.Type, a.Artists.Count))
        {
            menu.Add(MenuEntry.Separator);
            menu.Add(GoToArtist(artists.Select(x => new ArtistTarget(x.Id, x.Name)).ToList()));
        }
        if (CanShowFiles || (IsAdmin && !Offline)) menu.Add(MenuEntry.Separator);
        if (CanShowFiles) menu.Add(new(FileReveal.MenuLabel, Icons.Folder, () => ShowAlbumFile(a.Id, cover).Forget()));
        if (EditTagsEntry(async () => SortedAlbumTracks(await Api!.Album(a.Id)), a.Name, Art(a.Artwork, large: true) ?? AlbumArt(a.Id, "Original")) is { } edit)
            menu.Add(edit);
        if (IsAdmin && !Offline) menu.Add(new("Analyse again", Icons.Waveform, () => AnalyseAlbum(a, cover).Forget()));
        return menu;
    }

    /// <summary>Artist: Play next, Add to queue, favourite, and for admins Merge with….</summary>
    public IReadOnlyList<MenuEntry> ArtistMenu(ArtistTarget a)
    {
        var fav = IsFavourite(a.Id, a.Favorited);
        return
        [
            new("Play next", Icons.PlayNext, () => QueueArtist(a.Id, next: true).Forget()),
            new("Add to queue", Icons.AddToQueue, () => QueueArtist(a.Id, next: false).Forget()),
            ..(HasDownloads ? [DownloadEntry(a)] : Array.Empty<MenuEntry>()),
            new(fav ? "Remove from favourites" : "Add to favourites", Icons.Heart, () => SetFavourite(FavouriteKind.Artist, a.Id, !fav).Forget()) { Filled = fav },
            ..(IsAdmin && !Offline ? [MenuEntry.Separator, MergeWithEntry(a)] : Array.Empty<MenuEntry>()),
        ];
    }

    /// <summary>Playlist header ···: Rename, Add to queue, then for admins Edit tags, then Delete playlist.</summary>
    public IReadOnlyList<MenuEntry> PlaylistMenu(PlaylistTarget p)
    {
        List<MenuEntry> menu =
        [
            new("Rename", Icons.Rename, () => OpenRename(p.Id).Forget()),
            new("Add to queue", Icons.AddToQueue, () => QueuePlaylist(p.Id).Forget()),
            ..(HasDownloads ? [DownloadEntry(p)] : Array.Empty<MenuEntry>()),
            ConvertEntry(() => PlaylistTracks(p.Id)),
            ..(BurnEntry(p.Name, null, () => PlaylistTracks(p.Id)) is { } burn ? [burn] : Array.Empty<MenuEntry>()),
#if DEBUG
            PretendBurnEntry(p.Name, null, () => PlaylistTracks(p.Id)),
#endif
            MenuEntry.Separator,
        ];
        if (EditTagsEntry(() => PlaylistTracks(p.Id), p.Name, null) is { } edit)
            menu.AddRange([edit, MenuEntry.Separator]);
        menu.Add(new("Delete playlist", Icons.Trash, () => OpenDelete(p.Id, p.Name)) { Destructive = true });
        return menu;
    }

    private async Task<IReadOnlyList<SimpleTrackDto>> PlaylistTracks(Guid id) =>
        (await Api!.Playlist(id)).Tracks.OrderBy(t => t.Position).Select(t => t.Track).ToList();

    private MenuEntry GoToArtist(IReadOnlyList<ArtistTarget> artists) => artists.Count > 1
        ? new("Go to artist", Icons.Person) { Children = artists.Select(a => new MenuEntry(a.Name, Icons.Person, () => OpenArtist(a.Id, a.Name))).ToList() }
        : new("Go to artist", Icons.Person, artists.Count == 1 ? () => OpenArtist(artists[0].Id, artists[0].Name) : null);

    private MenuEntry AddToPlaylistEntry(IReadOnlyList<SimpleTrackDto> tracks) =>
        new("Add to playlist", Icons.AddToPlaylist) { Children = PlaylistChoices(() => Task.FromResult(tracks)) };

    /// <summary>Add to playlist ›: New playlist, a separator, then the playlists, most recently changed first.</summary>
    private IReadOnlyList<MenuEntry> PlaylistChoices(Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks)
    {
        List<MenuEntry> list = [new("New playlist", Icons.Plus, () => NewPlaylistWith(tracks).Forget())];
        if (Playlists.Count > 0) list.Add(MenuEntry.Separator);
        list.AddRange(Playlists.OrderByDescending(p => p.Playlist.UpdatedAt)
            .Select(p => new MenuEntry(p.Name, null, () => AddToPlaylist(p.Playlist.Id, p.Name, tracks).Forget()) { Mosaic = p.Mosaic }));
        return list;
    }

    // MARK: Actions

    /// <summary>
    /// Play next / Add to queue, then the toast with Undo. <paramref name="moving"/>: a queue row's own entry.
    /// <paramref name="text"/>: the toast's text in place of "Playing next" or "Added to queue".
    /// </summary>
    private void QueueTracks(IReadOnlyList<SimpleTrackDto> tracks, bool next, Uri? cover, Guid? moving = null, string? text = null)
    {
        if (tracks.Count == 0) return;
        if (moving is { } id) Player.Remove(id);
        var started = Player.Current is null;
        var items = tracks.Select(t => new QueueItem(t, null)).ToList();
        var remote = Player.Remote is not null;
        var ids = next ? Player.PlayNext(items) : Player.Enqueue(items);
        if (started) return;
        text ??= next ? "Playing next" : "Added to queue";
        // Nothing added (this computer can't play) shows no toast, so the banner saying so stays; another
        // device's queue gets the toast without Undo (the ids are that device's, unknown here).
        if (remote) ShowToast(new ToastViewModel(cover, text, null));
        else if (ids.Count > 0)
            ShowToast(new ToastViewModel(cover, text, () =>
            {
                Player.Remove(ids.ToHashSet());
                return Task.CompletedTask;
            }));
    }

    /// <summary>
    /// Start radio: the track, then up to 50 similar tracks, replace the queue with shuffle off and play the track.
    /// Nothing is saved. On failure the queue stays and the toast says why, with the track's cover.
    /// </summary>
    public async Task StartRadio(SimpleTrackDto t)
    {
        if (Offline)
        {
            ShowOfflineRadio();
            return;
        }
        IReadOnlyList<SimpleTrackDto> tracks;
        try
        {
            tracks = await Api!.RadioForTrack(t.Id);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Guard.Log($"start radio for {t.Id}", e);
            Tell(e, RadioText(none: e is CoralApiException { Status: System.Net.HttpStatusCode.NotFound }), AlbumArt(t.Album.Id));
            return;
        }
        if (tracks.Count == 0)
        {
            ShowToast(new ToastViewModel(AlbumArt(t.Album.Id), RadioText(none: true), null));
            return;
        }
        Player.Shuffle = false;
        // Every track after the first was recommended from it: their plays carry it as their seed.
        Player.Play(tracks.Select(x => new QueueItem(x, null, Seed: x.Id == t.Id ? null : t.Id)).ToList(), 0,
            new PlaybackContext(PlaybackContextKind.Radio, t.Id, t.Title));
    }

    private MenuEntry ShowFileEntry(SimpleTrackDto t) =>
        new(FileReveal.MenuLabel, Icons.Folder, () => ShowTrackFile(t.Id, AlbumArt(t.Album.Id)).Forget());

    /// <summary>
    /// Show in Explorer: the music files are on this computer. With the built-in server always; with a Coral server
    /// on this computer only for admins (the path comes from an admin endpoint). Never for a server elsewhere.
    /// </summary>
    public bool CanShowFiles => Api is not null && !Offline && (UsesBuiltInServer || (_serverIsLocal && IsAdmin));

    /// <summary>The built-in server in this process: paths come from it directly, with no request.</summary>
    private bool UsesBuiltInServer => Api is { } api && ThisComputer.IsBase(api.Base) && Local is { IsEmbedded: true };

    /// <summary>A track's path on this computer: from the built-in server, else from the local server's admin endpoint.</summary>
    private async Task<string?> FileOf(Guid trackId) =>
        UsesBuiltInServer ? await Local!.FileOf(trackId) : (await Api!.TrackFile(trackId)).Path;

    /// <summary>The tracks' files that are on this computer now, in the tracks' order.</summary>
    public async Task<IReadOnlyList<string>> FilesOf(IReadOnlyList<SimpleTrackDto> tracks)
    {
        var paths = await Task.WhenAll(tracks.Select(async t =>
        {
            try
            {
                return await FileOf(t.Id);
            }
            catch (CoralApiException e) when (!e.Unreachable)
            {
                Guard.Log($"file of track {t.Id}", e);
                return null;
            }
        }));
        // Away from the UI thread: a sleeping network drive can take seconds to answer.
        return await Task.Run(() => paths.OfType<string>().Where(File.Exists).ToList());
    }

    /// <summary>Opens the track's folder with the file selected; "Can’t find this file." when it's gone or its drive is off.</summary>
    public async Task ShowTrackFile(Guid trackId, Uri? cover)
    {
        string? path;
        try
        {
            path = await FileOf(trackId);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Guard.Log($"file of track {trackId}", e);
            if (e is CoralApiException { Unreachable: true })
            {
                Tell(e, cover: cover);
                return;
            }
            path = null;
        }
        // Away from the UI thread: a sleeping network drive can take seconds to answer.
        if (path is not { Length: > 0 } || !await Task.Run(() => File.Exists(path)))
        {
            Console.Error.WriteLine($"[Coral] can't find the file of track {trackId}: {path ?? "no path"}");
            ShowToast(new ToastViewModel(cover, "Can’t find this file.", null));
            return;
        }
        if (!await FileReveal.ShowAsync(path)) ShowToast(new ToastViewModel(cover, "Can’t open the folder.", null));
    }

    /// <summary>An album: its first track's folder, with that track selected.</summary>
    public async Task ShowAlbumFile(Guid albumId, Uri? cover)
    {
        SimpleTrackDto? first;
        try
        {
            first = SortedAlbumTracks(await Api!.Album(albumId)).FirstOrDefault();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Guard.Log($"album {albumId}", e);
            if (e is CoralApiException { Unreachable: true })
            {
                Tell(e, cover: cover);
                return;
            }
            first = null;
        }
        if (first is null)
        {
            ShowToast(new ToastViewModel(cover, "Can’t find this file.", null));
            return;
        }
        await ShowTrackFile(first.Id, cover);
    }

    /// <summary>Track details, from the track the list already loaded. The file's name and size follow from the server.</summary>
    public void ShowTrackDetails(SimpleTrackDto t)
    {
        var details = new TrackDetailsDialog(t, AlbumArt(t.Album.Id), TrackInfo.Notation);
        Modal = details;
        if (!Offline && Api is { } api) LoadFile(details, api).Forget();
    }

    private static async Task LoadFile(TrackDetailsDialog details, ICoralApi api) => details.File = await api.TrackFileInfo(details.Track.Id);

    /// <summary>Analyse again: admins, online, and tracks from 1 to 15 minutes (the server analyses only those).</summary>
    private bool CanAnalyse(SimpleTrackDto t) => IsAdmin && !Offline && t.DurationInSeconds is >= 60 and <= 15 * 60;

    /// <summary>Analyse again for one track: key, BPM and mood. The new values show the next time a list loads.</summary>
    public async Task AnalyseTrack(SimpleTrackDto t) =>
        await Analyse(() => Api!.AnalyseTrack(t.Id), _ => "Analysing this track.", AlbumArt(t.Album.Id), $"track {t.Id}");

    /// <summary>Analyse again for an album's tracks from 1 to 15 minutes.</summary>
    public async Task AnalyseAlbum(AlbumTarget a, Uri? cover) =>
        await Analyse(() => Api!.AnalyseAlbum(a.Id),
            n => n == 0 ? "No tracks to analyse." : $"Analysing {n} {(n == 1 ? "track" : "tracks")}.", cover, $"album {a.Id}");

    private Task Analyse(Func<Task<AnalysisQueuedDto>> request, Func<int, string> text, Uri? cover, string what) => Guard.Run(async () =>
    {
        var queued = await request();
        ShowToast(new ToastViewModel(cover, text(queued.Tracks), null));
    }, $"analyse {what}", e => Tell(e, cover: cover));

    private static string RadioText(bool none) => none ? "No similar tracks yet" : "Can’t start radio. Try again.";

    private async Task QueueAlbum(Guid id, bool next, Uri? cover) =>
        await Guarded(async () => QueueTracks(SortedAlbumTracks(await Api!.Album(id)), next, cover));

    /// <summary>Everything the artist released, newest first (iOS: up to 30 releases).</summary>
    private async Task QueueArtist(Guid id, bool next) => await Guarded(async () =>
    {
        var artist = await Api!.Artist(id);
        var releases = Discography.Newest(artist.Releases).Take(30).ToList();
        var albums = await Task.WhenAll(releases.Select(r => Api!.Album(r.Id)));
        var cover = releases.FirstOrDefault(r => r.Artworks is not null) is { } c ? Art(c.Artworks) : null;
        QueueTracks(albums.SelectMany(SortedAlbumTracks).ToList(), next, cover);
    });

    /// <summary>The card's play circle: the album or playlist from its first track, without opening it.</summary>
    public async Task PlayFromStart(MenuTarget target) => await Guarded(async () =>
    {
        switch (target)
        {
            case AlbumTarget a:
                var tracks = SortedAlbumTracks(await Api!.Album(a.Id));
                if (tracks.Count > 0) Play(tracks, 0, new PlaybackContext(PlaybackContextKind.Album, a.Id));
                break;
            case PlaylistTarget p:
                var list = (await Api!.Playlist(p.Id)).Tracks.OrderBy(t => t.Position).Select(t => QueueItem.Of(t, p.Id)).ToList();
                if (list.Count > 0) Player.Play(list, 0, new PlaybackContext(PlaybackContextKind.Playlist, p.Id));
                break;
            case TrackTarget t:
                Play([t.Track], 0, null);
                break;
        }
    });

    /// <summary>Whether playback started from this album or playlist, or the mix plays (its card's play circle then shows pause).</summary>
    public bool IsPlayingFrom(MenuTarget? target) => target switch
    {
        AlbumTarget a => Player.Context is { Kind: PlaybackContextKind.Album } c && c.Id == a.Id,
        PlaylistTarget p => Player.Context is { Kind: PlaybackContextKind.Playlist } c && c.Id == p.Id,
        TrackTarget t => Player.Current?.Track.Id == t.Track.Id,
        _ => false,
    };

    private async Task QueuePlaylist(Guid id) => await Guarded(async () =>
    {
        var p = await Api!.Playlist(id);
        var tracks = p.Tracks.OrderBy(t => t.Position).Select(t => t.Track).ToList();
        QueueTracks(tracks, next: false, Mosaic(p.Artworks).FirstOrDefault());
    });

    internal static IReadOnlyList<SimpleTrackDto> SortedAlbumTracks(AlbumDto a) =>
        a.Tracks.AlbumOrder();

    private async Task AddToPlaylist(Guid playlistId, string name, Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks, int? position = null) => await Guarded(async () =>
    {
        var list = await tracks();
        if (list.Count == 0) return;
        var before = (await Api!.Playlist(playlistId)).Tracks.Select(t => t.Id).ToHashSet();
        var after = await Api!.AddToPlaylist(playlistId, list.Select(t => t.Id).ToList(), position: position);
        var added = after.Tracks.Where(t => !before.Contains(t.Id)).Select(t => t.Id).ToList();
        await LoadSidebar();
        RefreshPlaylistPage(playlistId);
        ShowToast(new ToastViewModel(AlbumArt(list[0].Album.Id), $"Added to {name}", async () =>
        {
            await Guarded(async () =>
            {
                foreach (var ptid in added) await Api!.RemoveFromPlaylist(playlistId, ptid);
                await LoadSidebar();
                RefreshPlaylistPage(playlistId);
            });
        }));
    });

    private async Task RemoveFromPlaylist(Guid playlistId, Guid playlistTrackId) => await Guarded(async () =>
    {
        await Api!.RemoveFromPlaylist(playlistId, playlistTrackId);
        await LoadSidebar();
        RefreshPlaylistPage(playlistId);
    });

    private void RefreshPlaylistPage(Guid playlistId)
    {
        if (CurrentPage is PlaylistPageViewModel p && p.Id == playlistId) p.Reload().Forget();
    }

    // MARK: Favourites

    public enum FavouriteKind { Track, Album, Artist }

    /// <summary>Favourites changed in this session, over what the server sent with each item.</summary>
    private readonly Dictionary<Guid, bool> _favourites = [];

    public bool IsFavourite(Guid id, bool fromServer) => _favourites.TryGetValue(id, out var f) ? f : fromServer;

    /// <summary>Records a favourite the pages changed themselves, so menus opened later agree.</summary>
    public void NoteFavourite(Guid id, bool favourite) => _favourites[id] = favourite;

    public async Task SetFavourite(FavouriteKind kind, Guid id, bool favourite)
    {
        _favourites[id] = favourite;
        if (kind == FavouriteKind.Track && Player.Current?.Track.Id == id) NowPlaying.Favorited = favourite;
        await Guarded(() => kind switch
        {
            FavouriteKind.Track => Api!.SetFavoriteTrack(id, favourite),
            FavouriteKind.Album => Api!.SetFavoriteAlbum(id, favourite),
            _ => Api!.SetFavoriteArtist(id, favourite),
        }, () =>
        {
            _favourites[id] = !favourite;
            if (kind == FavouriteKind.Track && Player.Current?.Track.Id == id) NowPlaying.Favorited = !favourite;
        });
    }

    // MARK: Toast

    [ObservableProperty] private ToastViewModel? _toast;
    private int _toastVersion;
    private bool _toastHovered;

    /// <summary>
    /// Shows a toast for its <see cref="Lifetime"/>; it stays while hovered or while its button has
    /// keyboard focus, and the time starts again when that ends. A new one replaces the old.
    /// </summary>
    public void ShowToast(ToastViewModel toast)
    {
        Toast = toast;
        ++_toastVersion;
        if (!Stays(toast) && !_toastHovered) ExpireToast(_toastVersion).Forget();
    }

    /// <summary>Shown while music plays here already, a toast that waits for music goes by itself like the others.</summary>
    private bool Stays(ToastViewModel toast) => toast.Sticky && !(toast.UntilMusicPlays && MusicPlaysHere);

    /// <summary>Not another device's music, which the player shows too.</summary>
    private bool MusicPlaysHere => Player is { Remote: null, Playing: true };

    private void DismissWhenMusicPlays()
    {
        if (Toast is { UntilMusicPlays: true } && MusicPlaysHere) Toast = null;
    }

    /// <summary>
    /// How long a toast shows once nothing holds it: 4 seconds when there is something to do or a second line to
    /// read, else 2.5.
    /// </summary>
    internal static TimeSpan Lifetime(ToastViewModel toast) =>
        TimeSpan.FromSeconds(toast.HasAction || toast.HasDetail ? 4 : 2.5);

    /// <summary>A Play on banner as a toast (two lines, the device glyph).</summary>
    public void ShowBanner(Coral.Desktop.Playback.Banner banner) =>
        ShowToast(new ToastViewModel(null, banner.Title, null)
        {
            Icon = banner.Icon,
            Detail = banner.Detail.Length > 0 ? banner.Detail : null,
            Pill = banner.Pill,
            PillAction = banner.PillAction,
            Sticky = banner.Sticky,
            OpensMenu = banner.OpensMenu,
        });

    /// <summary>Takes a Play on banner away (anything plays, on any device).</summary>
    public void DismissBanner()
    {
        if (Toast is { Sticky: true, UntilMusicPlays: false }) Toast = null;
    }

    [RelayCommand]
    private void ToastPill()
    {
        var action = Toast?.PillAction;
        if (Toast is not { OpensMenu: true }) Toast = null;
        action?.Invoke();
    }

    /// <summary>The pointer is over the toast, or its button has keyboard focus: it stays; let go, its time starts again.</summary>
    public void HoverToast(bool held)
    {
        _toastHovered = held;
        ++_toastVersion;
        if (!held && Toast is { } toast && !Stays(toast)) ExpireToast(_toastVersion).Forget();
    }

    private async Task ExpireToast(int version)
    {
        if (Toast is not { } toast) return;
        await Task.Delay(Lifetime(toast), Player.Time);
        if (version == _toastVersion && !_toastHovered) Toast = null;
    }

    [RelayCommand]
    private async Task UndoToast()
    {
        var undo = Toast?.UndoAction;
        Toast = null;
        if (undo is not null) await Guarded(undo);
    }

    // MARK: Modals (artist chooser, dialogs)

    /// <summary>The dialog over the window, or null. The scrim and Esc close it.</summary>
    [ObservableProperty] private object? _modal;

    /// <summary>Esc, the scrim and Cancel. The GPU offer answers only from its own buttons, and a wizard that adds
    /// folders and a cover save wait for the answer.</summary>
    [RelayCommand]
    private void CloseModal()
    {
        if (Modal is GpuOfferDialog or AddMusicWizard { Busy: true } or MusicFolderDialog { Busy: true } or RemoveFolderDialog { Busy: true }
            or CoverDialog { Busy: true } or BurnCdDialog { Stays: true }) return;
        // The tag editor with typed values asks first; the question's Keep editing goes back to it as it was. A save
        // or a rename that runs goes on, and its progress moves to a toast
        if (Modal is TagEditorDialog { HasChanges: true } editor)
        {
            Modal = new ConfirmDialog("Discard your changes?", "", "Discard", () => { Modal = null; return Task.CompletedTask; }, "Keep editing", editor);
            return;
        }
        // A question or a cover over another dialog goes back to it
        if ((Modal as IDialogOver)?.Back is { } back)
        {
            Modal = back;
            return;
        }
        // Quick search also drops its search in flight and a waiting Enter.
        if (Modal is QuickSearchViewModel quick) quick.Close();
        if (Modal is BurnCdDialog burn) burn.Close();
        Modal = null;
    }

    /// <summary>The artist line on an album with 2+ album artists opens the chooser; one artist opens straight away.</summary>
    public void ChooseArtist(IReadOnlyList<SimpleArtistDto> artists)
    {
        if (artists.Count == 1) OpenArtist(artists[0].Id, artists[0].Name);
        else if (artists.Count > 1)
            Modal = new ArtistChooserViewModel(artists.Select(a => new ChooserArtist(a.Name, () =>
            {
                Modal = null;
                OpenArtist(a.Id, a.Name);
            })).ToList());
    }

    // MARK: Failures

    /// <summary>
    /// Runs what the user asked for. A failure undoes what <paramref name="rollback"/> undoes, is logged, and its toast says why.
    /// </summary>
    /// <param name="failed">The action's own failure line; null says what went wrong.</param>
    public Task Guarded(Func<Task> call, Action? rollback = null, string? failed = null, [CallerMemberName] string what = "")
    {
        var api = Api;
        return Guard.Run(call, what, e =>
        {
            // The library was closed meanwhile (switched or signed out): its failure says nothing about the new one.
            if (e is not CoralApiException || Api == api) Tell(e, failed);
        }, rollback);
    }

    /// <summary>The toast for something the user asked for that failed, once per click. None while the server restarts on purpose.</summary>
    internal void Tell(Exception e, string? failed = null, Uri? cover = null)
    {
        if (e is CoralApiException && ServerRestarting) return;
        if (e is CoralApiException { Unreachable: true }) GoOffline();
        ShowToast(new ToastViewModel(cover, failed ?? Guard.Text(e), null));
    }
}
