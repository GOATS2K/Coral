using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Coral.Desktop.Api;
using Coral.Desktop.Playback;
using Coral.Desktop.Theme;

namespace Coral.Desktop.ViewModels;

/// <summary>
/// One row of a W4 menu: an 18px icon and a 15px label, or a hairline separator. A row with
/// <see cref="Children"/> opens a submenu; <see cref="Mosaic"/> replaces the icon with a 24px playlist mosaic.
/// </summary>
public sealed record MenuEntry(string Label, string? Icon = null, Action? Pick = null)
{
    public bool Destructive { get; init; }
    public bool IsSeparator { get; init; }
    public IReadOnlyList<MenuEntry>? Children { get; init; }
    public IReadOnlyList<Uri>? Mosaic { get; init; }
    /// <summary>Sort menus: a checkmark column, ticked on the current order.</summary>
    public bool? Checked { get; init; }

    public static MenuEntry Separator { get; } = new("") { IsSeparator = true };
}

/// <summary>What a ··· or a right-click is about.</summary>
public abstract record MenuTarget;

/// <param name="QueueId">Set on Queue page rows: the queue menu.</param>
/// <param name="PlaylistTrackId">Set on Playlist page rows: adds Remove from playlist.</param>
public sealed record TrackTarget(SimpleTrackDto Track, Guid? QueueId = null, Guid? PlaylistId = null, Guid? PlaylistTrackId = null) : MenuTarget;

public sealed record AlbumTarget(Guid Id, string Name, IReadOnlyList<SimpleArtistDto> Artists, ArtworkDto? Artwork, bool Favorited = false) : MenuTarget;

public sealed record ArtistTarget(Guid Id, string Name, bool Favorited = false) : MenuTarget;

public sealed record PlaylistTarget(Guid Id, string Name) : MenuTarget;

/// <summary>W4 toast: a 48px glass pill above the player bar after Play next, Add to queue or Add to playlist.</summary>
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
    /// <summary>W8 banners: an accent pill ("Play here") and its action.</summary>
    public string? Pill { get; init; }
    public Action? PillAction { get; init; }
    public bool HasPill => Pill is not null;
    /// <summary>Stays until acted on or taken away (W8 "went offline"), instead of 4 seconds.</summary>
    public bool Sticky { get; init; }
    /// <summary>W9: the pill opens the Play on menu (a quiet pill), and the banner stays while it's open.</summary>
    public bool OpensMenu { get; init; }
}

/// <summary>A name in the album artist chooser (60px row: person tile, name 17, chevron).</summary>
public sealed partial class ChooserArtist(string name, Action open)
{
    public string Name { get; } = name;

    [RelayCommand]
    private void Open() => open();
}

/// <summary>W4 album artist chooser: a 400px dialog, "Artists".</summary>
public sealed class ArtistChooserViewModel(IReadOnlyList<ChooserArtist> artists)
{
    public IReadOnlyList<ChooserArtist> Artists { get; } = artists;
}

public sealed partial class ShellViewModel
{
    // MARK: Menus (W4)

    /// <summary>The menu for whatever a ··· or right-click came from, or null when it has none.</summary>
    public IReadOnlyList<MenuEntry>? MenuFor(object? source) => source switch
    {
        TrackRowViewModel r => TrackMenu(r.Target),
        CardViewModel { Target: { } t } => MenuFor(t),
        ListRowViewModel { Target: { } t } => MenuFor(t),
        ArtistCellViewModel { Id: { } id } c => ArtistMenu(new ArtistTarget(id, c.Name)),
        TrackTarget t => TrackMenu(t),
        AlbumTarget a => AlbumMenu(a),
        ArtistTarget a => ArtistMenu(a),
        PlaylistTarget p => PlaylistMenu(p),
        AlbumPageViewModel { Album: { } a } p => AlbumMenu(new AlbumTarget(a.Id, a.Name, a.Artists, a.Artworks, p.Favorited)),
        ArtistPageViewModel p => ArtistMenu(new ArtistTarget(p.Id, p.Name, p.Favorited)),
        PlaylistPageViewModel p => PlaylistMenu(new PlaylistTarget(p.Id, p.Title)),
        Player { Current: { } q } => TrackMenu(new TrackTarget(q.Track)),
        NowPlayingViewModel when Player.Current is { } q => TrackMenu(new TrackTarget(q.Track)),
        _ => null,
    };

    /// <summary>
    /// Track: Play next, Add to queue, Add to playlist ›, favourite, then Go to Album / Go to Artist; a queue row
    /// swaps Add to queue for Remove from queue at the end; a playlist row ends with Remove from playlist.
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
        if (!inQueue) menu.Add(new("Add to queue", Icons.AddToQueue, () => QueueTracks([t], next: false, AlbumArt(t.Album.Id))));
        menu.Add(AddToPlaylistEntry([t]));
        if (HasDownloads) menu.Add(DownloadEntry(target));
        menu.Add(new(fav ? "Remove from favourites" : "Add to favourites", Icons.Heart, () => _ = SetFavourite(FavouriteKind.Track, t.Id, !fav)));
        menu.Add(MenuEntry.Separator);
        if (!(CurrentPage is AlbumPageViewModel page && page.Id == t.Album.Id))
            menu.Add(new("Go to Album", Icons.GoToAlbum, () => OpenAlbum(t.Album.Id)));
        var main = t.Artists.Where(a => a.Role == ArtistRole.Main).ToList();
        menu.Add(GoToArtist((main.Count > 0 ? main : t.Artists.Take(1)).Select(a => new ArtistTarget(a.Id, a.Name)).ToList()));
        if (inQueue)
        {
            menu.Add(MenuEntry.Separator);
            menu.Add(new("Remove from queue", Icons.Trash, () => Player.Remove(target.QueueId!.Value)) { Destructive = true });
        }
        else if (target is { PlaylistId: { } pid, PlaylistTrackId: { } ptid })
        {
            menu.Add(MenuEntry.Separator);
            menu.Add(new("Remove from playlist", Icons.Trash, () => _ = RemoveFromPlaylist(pid, ptid)) { Destructive = true });
        }
        return menu;
    }

    /// <summary>Album: Play next, Add to queue, Add to playlist ›, favourite, then Go to Artist (a submenu with 2+).</summary>
    public IReadOnlyList<MenuEntry> AlbumMenu(AlbumTarget a)
    {
        var cover = Art(a.Artwork) ?? AlbumArt(a.Id);
        var fav = IsFavourite(a.Id, a.Favorited);
        List<MenuEntry> menu =
        [
            new("Play next", Icons.PlayNext, () => _ = QueueAlbum(a.Id, next: true, cover)),
            new("Add to queue", Icons.AddToQueue, () => _ = QueueAlbum(a.Id, next: false, cover)),
            new("Add to playlist", Icons.AddToPlaylist) { Children = PlaylistChoices(async () => SortedAlbumTracks(await Api!.Album(a.Id))) },
            ..(HasDownloads ? [DownloadEntry(a)] : Array.Empty<MenuEntry>()),
            new(fav ? "Remove from favourites" : "Add to favourites", Icons.Heart, () => _ = SetFavourite(FavouriteKind.Album, a.Id, !fav)),
        ];
        if (a.Artists.Count == 0) return menu;
        menu.Add(MenuEntry.Separator);
        menu.Add(GoToArtist(a.Artists.Select(x => new ArtistTarget(x.Id, x.Name)).ToList()));
        return menu;
    }

    /// <summary>Artist: Play next, Add to queue, favourite, then Discography.</summary>
    public IReadOnlyList<MenuEntry> ArtistMenu(ArtistTarget a)
    {
        var fav = IsFavourite(a.Id, a.Favorited);
        return
        [
            new("Play next", Icons.PlayNext, () => _ = QueueArtist(a.Id, next: true)),
            new("Add to queue", Icons.AddToQueue, () => _ = QueueArtist(a.Id, next: false)),
            ..(HasDownloads ? [DownloadEntry(a)] : Array.Empty<MenuEntry>()),
            new(fav ? "Remove from favourites" : "Add to favourites", Icons.Heart, () => _ = SetFavourite(FavouriteKind.Artist, a.Id, !fav)),
            MenuEntry.Separator,
            new("Discography", Icons.GridView, () => OpenDiscography(a.Id, a.Name)),
        ];
    }

    /// <summary>Playlist header ···: Rename, Add to queue, then Delete playlist.</summary>
    public IReadOnlyList<MenuEntry> PlaylistMenu(PlaylistTarget p) =>
    [
        new("Rename", Icons.Rename, () => _ = OpenRename(p.Id)),
        new("Add to queue", Icons.AddToQueue, () => _ = QueuePlaylist(p.Id)),
        ..(HasDownloads ? [DownloadEntry(p)] : Array.Empty<MenuEntry>()),
        MenuEntry.Separator,
        new("Delete playlist", Icons.Trash, () => OpenDelete(p.Id, p.Name)) { Destructive = true },
    ];

    private MenuEntry GoToArtist(IReadOnlyList<ArtistTarget> artists) => artists.Count > 1
        ? new("Go to Artist", Icons.Person) { Children = artists.Select(a => new MenuEntry(a.Name, Icons.Person, () => OpenArtist(a.Id, a.Name))).ToList() }
        : new("Go to Artist", Icons.Person, artists.Count == 1 ? () => OpenArtist(artists[0].Id, artists[0].Name) : null);

    private MenuEntry AddToPlaylistEntry(IReadOnlyList<SimpleTrackDto> tracks) =>
        new("Add to playlist", Icons.AddToPlaylist) { Children = PlaylistChoices(() => Task.FromResult(tracks)) };

    /// <summary>Add to playlist ›: New playlist, a separator, then the playlists, most recently changed first.</summary>
    private IReadOnlyList<MenuEntry> PlaylistChoices(Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks)
    {
        List<MenuEntry> list = [new("New playlist", Icons.Plus, () => _ = NewPlaylistWith(tracks))];
        if (Playlists.Count > 0) list.Add(MenuEntry.Separator);
        list.AddRange(Playlists.OrderByDescending(p => p.Playlist.UpdatedAt)
            .Select(p => new MenuEntry(p.Name, null, () => _ = AddToPlaylist(p.Playlist.Id, p.Name, tracks)) { Mosaic = p.Mosaic }));
        return list;
    }

    // MARK: Actions

    /// <summary>Play next / Add to queue, then the toast with Undo. <paramref name="moving"/>: a queue row's own entry.</summary>
    private void QueueTracks(IReadOnlyList<SimpleTrackDto> tracks, bool next, Uri? cover, Guid? moving = null)
    {
        if (tracks.Count == 0) return;
        if (moving is { } id) Player.Remove(id);
        var started = Player.Current is null;
        var items = tracks.Select(t => new QueueItem(t, null)).ToList();
        var ids = next ? Player.PlayNext(items) : Player.Enqueue(items);
        if (started) return;
        ShowToast(new ToastViewModel(cover, next ? "Playing next" : "Added to queue", () =>
        {
            Player.Remove(ids.ToHashSet());
            return Task.CompletedTask;
        }));
    }

    private async Task QueueAlbum(Guid id, bool next, Uri? cover) =>
        await Guarded(async () => QueueTracks(SortedAlbumTracks(await Api!.Album(id)), next, cover));

    /// <summary>Everything the artist released, newest first (iOS: up to 30 releases).</summary>
    private async Task QueueArtist(Guid id, bool next) => await Guarded(async () =>
    {
        var artist = await Api!.Artist(id);
        var releases = DiscographyPageViewModel.Newest(artist.Releases).Take(30).ToList();
        var albums = await Task.WhenAll(releases.Select(r => Api!.Album(r.Id)));
        var cover = releases.FirstOrDefault(r => r.Artworks is not null) is { } c ? Art(c.Artworks) : null;
        QueueTracks(albums.SelectMany(SortedAlbumTracks).ToList(), next, cover);
    });

    private async Task QueuePlaylist(Guid id) => await Guarded(async () =>
    {
        var p = await Api!.Playlist(id);
        var tracks = p.Tracks.OrderBy(t => t.Position).Select(t => t.Track).ToList();
        QueueTracks(tracks, next: false, Mosaic(p.Artworks).FirstOrDefault());
    });

    internal static IReadOnlyList<SimpleTrackDto> SortedAlbumTracks(AlbumDto a) =>
        a.Tracks.AlbumOrder();

    private async Task AddToPlaylist(Guid playlistId, string name, Func<Task<IReadOnlyList<SimpleTrackDto>>> tracks) => await Guarded(async () =>
    {
        var list = await tracks();
        if (list.Count == 0) return;
        var before = (await Api!.Playlist(playlistId)).Tracks.Select(t => t.Id).ToHashSet();
        var after = await Api!.AddToPlaylist(playlistId, list.Select(t => t.Id).ToList());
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
        if (CurrentPage is PlaylistPageViewModel p && p.Id == playlistId) _ = p.Reload();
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

    /// <summary>Shows a toast for 4 seconds (longer while hovered); a new one replaces the old.</summary>
    public void ShowToast(ToastViewModel toast)
    {
        Toast = toast;
        ++_toastVersion;
        if (!toast.Sticky) _ = ExpireToast(_toastVersion);
    }

    /// <summary>W8: a Play on banner as the W4 toast (two lines, the device glyph).</summary>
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

    /// <summary>W8: takes a sticky banner away (anything plays).</summary>
    public void DismissBanner()
    {
        if (Toast is { Sticky: true }) Toast = null;
    }

    [RelayCommand]
    private void ToastPill()
    {
        var action = Toast?.PillAction;
        if (Toast is not { OpensMenu: true }) Toast = null;
        action?.Invoke();
    }

    public void HoverToast(bool hovered)
    {
        _toastHovered = hovered;
        if (!hovered && Toast is { Sticky: false }) _ = ExpireToast(++_toastVersion);
    }

    private async Task ExpireToast(int version)
    {
        await Task.Delay(TimeSpan.FromSeconds(4));
        if (version == _toastVersion && !_toastHovered) Toast = null;
    }

    [RelayCommand]
    private async Task UndoToast()
    {
        var undo = Toast?.UndoAction;
        Toast = null;
        if (undo is not null) await undo();
    }

    // MARK: Modals (artist chooser, W5 dialogs)

    /// <summary>The dialog over the window, or null. The scrim and Esc close it.</summary>
    [ObservableProperty] private object? _modal;

    [RelayCommand] private void CloseModal() => Modal = null;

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

    /// <summary>Runs a server call; a failure undoes what <paramref name="rollback"/> undoes and is reported.</summary>
    public async Task Guarded(Func<Task> call, Action? rollback = null)
    {
        try
        {
            await call();
        }
        catch (CoralApiException e)
        {
            rollback?.Invoke();
            Failed(e);
        }
    }
}
