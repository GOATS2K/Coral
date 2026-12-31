import type { GoneTrack } from '../ui/GoneRow'
import { getDefaultStore } from 'jotai'
import { api, APIError, get, type Artwork, type PlaylistSummary, type SimpleAlbum, type Track } from '../api/client'
import { cachedPlaylists, playlistChanged } from '../api/queries'
import * as engine from '../player/engine'
import { openMerge } from '../state/artistNames'
import { albumsAtom, indexAtom, queueAtom, userAtom, type QueueItem } from '../state/atoms'
import type { MenuItem, MenuSpec } from '../state/menu'
import { openDialog, openTrackDetails } from '../state/dialog'
import { showToast } from '../state/toast'
import { canHaveTracklist, findAgain, hasTracklist, inMixes, makeTracklists, markMix, removeTracklist } from './mixes'
import { Mosaic } from '../ui/Cover'
import * as I from '../ui/icons'
import { trackArtwork } from './albums'
import { analyseAlbum, analyseTrack, canAnalyseAlbum, canAnalyseTrack } from './analysis'
import { isFavourite, setFavourite, type FavouriteKind } from './favourite'
import { isCompilation, isVariousArtists } from './format'
import { go } from './nav'
import { hideFromRecommendations, isExcluded, recommendAgain } from './recommendations'
import { albumTracks, artistTracks } from './tracks'
import { openTagEditor } from '../state/tagEditor'
import { sharingAtom } from '../state/share'
import { patterns } from '../ui/tagPattern'
import { loadSettings, readTags } from './tagEditing'

/** Menus for tracks, queue rows, albums, artists and playlists. */

const store = getDefaultStore()
type Load = Track[] | (() => Promise<Track[]>)
const tracksOf = async (load: Load) => typeof load === 'function' ? load() : load

/** A pick puts at most this many tracks in the queue (the queue stays at 501 tracks or fewer, as Play does). */
const MaxQueued = 500

/** Play next / Add to queue, then the toast with Undo. */
async function enqueue(load: Load, playNext: boolean, artwork?: Artwork | null, capped = false) {
  try {
    const all = await tracksOf(load)
    if (!all.length) return
    const tracks = capped ? all.slice(0, MaxQueued) : all
    const keys = engine.addToQueue(tracks, playNext)
    const text = tracks.length < all.length ? `Added the first ${MaxQueued} tracks.` : playNext ? 'Playing next' : 'Added to queue'
    showToast({ text, artwork, undo: () => engine.removeManyFromQueue(keys) })
  } catch (e) {
    console.warn('[menu] queue', e)
  }
}


const removeEntries = async (playlistId: string, entryIds: string[]) => {
  for (const playlistTrackId of entryIds) await get(api.DELETE('/api/playlists/{playlistId}/tracks/{playlistTrackId}', { params: { path: { playlistId, playlistTrackId } } }))
}

/** The server's own message, or that it can't be reached. */
function addFailed(e: unknown) {
  console.warn('[menu] add to playlist', e)
  showToast({ text: e instanceof Error ? e.message : 'Something went wrong.' })
}

/**
 * Adds at the end, or from the place `at` on, then "Added to <name>" with Undo. Undo takes out only the entries this add made, then calls
 * `onUndo`. True once the server has them.
 */
export async function addTracksToPlaylist(playlistId: string, name: string, tracks: Track[], onUndo?: () => void, at?: number) {
  if (!tracks.length) return false
  try {
    const p = await get(api.POST('/api/playlists/{playlistId}/tracks', { params: { path: { playlistId } }, body: { trackIds: tracks.map((t) => t.id), position: at } }))
    // Without a place the server appends: this add's entries are the last ones, by position.
    const byPosition = [...p.tracks].sort((a, b) => a.position - b.position)
    const added = (at === undefined ? byPosition.slice(-tracks.length) : byPosition.filter((x) => x.position >= at && x.position < at + tracks.length)).map((x) => x.id)
    void playlistChanged()
    showToast({
      text: `Added to ${name}`, artwork: artworkOf(tracks[0]),
      undo: () => {
        onUndo?.()
        void removeEntries(playlistId, added).catch((e: unknown) => console.warn('[menu] undo add to playlist', e)).finally(() => void playlistChanged())
      },
    })
    return true
  } catch (e) {
    addFailed(e)
    return false
  }
}

async function addToPlaylist(playlistId: string, name: string, load: Load) {
  try {
    await addTracksToPlaylist(playlistId, name, await tracksOf(load))
  } catch (e) {
    addFailed(e)
  }
}

/** Add to playlist ›: New playlist, then the playlists, most recently changed first. */
function playlistItems(load: Load): MenuItem {
  const lists = [...cachedPlaylists()].sort((a, b) => b.updatedAt.localeCompare(a.updatedAt))
  return {
    label: 'Add to playlist', icon: <I.Playlists />, submenuLabel: 'Add to playlist',
    submenu: [
      [{ label: 'New playlist', icon: <I.Plus />, onSelect: () => openDialog({ kind: 'new', tracks: () => tracksOf(load) }) }],
      lists.map((p) => ({ label: p.name, icon: <Mosaic artworks={p.artworks} tiny />, onSelect: () => void addToPlaylist(p.id, p.name, load) })),
    ],
  }
}

function favouriteItem(kind: FavouriteKind, id: string, initial: boolean): MenuItem {
  const on = isFavourite(kind, id, initial)
  return { label: on ? 'Remove from favourites' : 'Add to favourites', icon: <I.Heart filled={on} />, onSelect: () => void setFavourite(kind, id, !on) }
}

/** Go to artist; with 2+ artists a submenu of their names. Never Various Artists; none left, no item. */
function artistItem(all: { id: string; name: string }[]): MenuItem | null {
  const artists = all.filter((a) => !isVariousArtists(a.name))
  if (!artists.length) return null
  if (artists.length === 1) return { label: 'Go to artist', icon: <I.Person />, onSelect: () => go(`/artists/${artists[0].id}`) }
  return {
    label: 'Go to artist', icon: <I.Person />, submenuLabel: 'Artists',
    submenu: [artists.map((a) => ({ label: a.name, icon: <I.Person />, onSelect: () => go(`/artists/${a.id}`) }))],
  }
}

const mainArtists = (t: Track) => {
  const main = t.artists.filter((a) => a.role === 'Main')
  return main.length ? main : t.artists
}
export const artworkOf = (t: Track) => trackArtwork(t, store.get(albumsAtom))
const compact = (items: (MenuItem | null | false)[]) => items.filter((x): x is MenuItem => !!x)

/** Start radio: the track, then up to 50 similar tracks, replace the queue and play. Nothing is saved. */
async function startRadio(t: Track) {
  try {
    const tracks = await get(api.GET('/api/tracks/{trackId}/radio', { params: { path: { trackId: t.id } } }))
    if (!tracks?.length) throw new APIError(404, 'No recommendations for this track.')
    engine.playTracks(tracks, 0, { kind: 'radio', id: t.id, name: t.title }, false)
  } catch (e) {
    console.warn('[menu] start radio', e)
    const none = e instanceof APIError && e.status === 404
    showToast({ text: none ? 'No similar tracks yet' : 'Can’t start radio. Try again.', artwork: artworkOf(t) })
  }
}

export interface TrackMenuOptions {
  /** On the album's own page Go to album is hidden. */
  albumId?: string
  /** In a playlist: a last group with Remove from playlist. */
  playlist?: { id: string; entryId: string }
  /** On the mix's own page: what to do with its tracklist. */
  mixPage?: boolean
}

export function trackMenu(t: Track, opts: TrackMenuOptions = {}): MenuSpec {
  const groups: MenuItem[][] = [
    [
      { label: 'Play next', icon: <I.PlayNext />, onSelect: () => void enqueue([t], true, artworkOf(t)) },
      { label: 'Add to queue', icon: <I.AddToQueue />, onSelect: () => void enqueue([t], false, artworkOf(t)) },
      { label: 'Start radio', icon: <I.Radio />, onSelect: () => void startRadio(t) },
      playlistItems([t]),
      favouriteItem('track', t.id, t.favorited),
    ],
    compact([
      opts.albumId !== t.album.id && { label: 'Go to album', icon: <I.Albums />, onSelect: () => go(`/albums/${t.album.id}`) },
      artistItem(mainArtists(t)),
      !opts.mixPage && tracklistItem(t),
    ]),
  ]
  groups.push(compact([trackDetailsItem(t), editTagsItem([t]), analyseTrackItem(t), !opts.mixPage && mixesItem(t)]))
  groups.push([recommendItem(t)])
  if (opts.mixPage) {
    groups.push([
      { label: 'Find tracks again', icon: <I.Search />, onSelect: () => void findAgain(t) },
      { label: 'Remove tracklist', icon: <I.Trash />, destructive: true, onSelect: () => void removeTracklist(t) },
    ])
  }
  if (opts.playlist) {
    const { id, entryId } = opts.playlist
    groups.push([removeEntryItem(id, entryId)])
  }
  // 272 wide so 'Don’t recommend this track' fits
  return { label: `Options for ${t.title}`, width: 272, groups }
}

function removeEntryItem(playlistId: string, entryId: string): MenuItem {
  return {
    label: 'Remove from playlist', icon: <I.Trash />, destructive: true,
    onSelect: () => void get(api.DELETE('/api/playlists/{playlistId}/tracks/{playlistTrackId}', { params: { path: { playlistId, playlistTrackId: entryId } } }))
      .then(() => void playlistChanged(), (e: unknown) => console.warn('[menu] remove from playlist', e)),
  }
}

/** A greyed row's menu: it can only leave the list. No playlist: Favourites. */
export function goneMenu(t: GoneTrack, playlistId?: string): MenuSpec {
  return { label: `Options for ${t.title}`, width: 272, groups: [[playlistId ? removeEntryItem(playlistId, t.id) : favouriteItem('track', t.trackId, true)]] }
}

/** A mix opens its tracklist. Another track too long to be one tune can get one. */
function tracklistItem(t: Track): MenuItem | false {
  if (hasTracklist(t)) return { label: 'Go to tracklist', icon: <I.Waveform />, onSelect: () => go(`/mixes/${t.id}`) }
  return canHaveTracklist(t) && { label: 'Make a tracklist', icon: <I.Sparkle />, onSelect: () => void makeTracklists([t]) }
}

function mixesItem(t: Track): MenuItem | false {
  if (inMixes(t)) return { label: 'Remove from Mixes', icon: <I.Minus />, onSelect: () => void markMix(t, false) }
  return canHaveTracklist(t) && { label: 'Add to Mixes', icon: <I.Plus />, onSelect: () => void markMix(t, true) }
}

/** Hide the track from recommendations, or recommend it again when it is hidden. */
function recommendItem(t: Track): MenuItem {
  return isExcluded(t.id)
    ? { label: 'Recommend this track again', icon: <I.Sparkle />, onSelect: () => void recommendAgain(t, artworkOf(t)) }
    : { label: 'Don’t recommend this track', icon: <I.NoRecommend />, onSelect: () => void hideFromRecommendations(t, artworkOf(t)) }
}

function trackDetailsItem(t: Track): MenuItem {
  return { label: 'Track details', icon: <I.PianoKeys />, onSelect: () => openTrackDetails(t) }
}

/** Admins: the tag editor for a track, an album, a playlist or picked rows. */
function editTagsItem(of: Track[] | (() => Promise<Track[]>), name?: string, artworks?: Artwork | null): MenuItem | false {
  const open = async () => {
    try {
      const tracks = typeof of === 'function' ? await of() : of
      const ids = tracks.map((t) => t.id)
      const albums = new Set(tracks.map((t) => t.album.id))
      const [files, settings] = await Promise.all([readTags(ids), loadSettings()])
      patterns.recent = settings.recentNames
      openTagEditor({
        title: name ?? (tracks.length === 1 ? tracks[0].title : `${tracks.length} tracks`), artwork: artworks ?? artworkOf(tracks[0]),
        files, saveTo: settings.saveTo, albumId: albums.size === 1 ? [...albums][0] : undefined,
      })
    } catch (e) {
      showToast({ text: e instanceof Error ? e.message : 'Coral could not read the tags.' })
    }
  }
  return store.get(userAtom)?.role === 'Admin' && { label: 'Edit tags', icon: <I.Pencil />, onSelect: () => void open() }
}

/** Admins: key, BPM and mood again for this track. */
function analyseTrackItem(t: Track): MenuItem | false {
  return canAnalyseTrack(t) && { label: 'Analyse again', icon: <I.Waveform />, onSelect: () => void analyseTrack(t, artworkOf(t)) }
}

/** Main artists first, then guests, then remixers, as on iOS; guests read "Featured". */
const roleRank = { Main: 0, Guest: 1, Remixer: 2 } as const
const roleLabel = { Main: 'Main', Guest: 'Featured', Remixer: 'Remixer' } as const

/**
 * The player bar's ···: the iOS Now playing items, less Play next (it's playing), Download (not on web)
 * and Equalizer; then the album and every artist with their role.
 */
export function playerMenu(t: Track): MenuSpec {
  return {
    label: `Options for ${t.title}`,
    width: 300,
    groups: [
      [
        { label: 'Add to queue', icon: <I.AddToQueue />, onSelect: () => void enqueue([t], false, artworkOf(t)) },
        playlistItems([t]),
      ],
      compact([
        { label: 'Go to album', icon: <I.Albums />, detail: t.album.name, onSelect: () => go(`/albums/${t.album.id}`) },
        tracklistItem(t),
        favouriteItem('track', t.id, t.favorited),
        trackDetailsItem(t),
        recommendItem(t),
      ]),
      t.artists.length ? [
        { label: 'Artists', header: true },
        ...[...t.artists].sort((a, b) => roleRank[a.role] - roleRank[b.role])
          .map((a) => ({ label: a.name, icon: <I.Person />, detail: roleLabel[a.role], onSelect: () => go(`/artists/${a.id}`) })),
      ] : [],
    ],
  }
}

/** One artist's files without an album name, also those added later. The server doesn't share it either. */
const unknownAlbum = 'Unknown Album'

/** On a shared album: only what a visitor can do. The playing track has no Play next, as in playerMenu. */
export function sharedTrackMenu(t: Track, opts: { download?: () => void; playing?: boolean }): MenuSpec {
  return {
    label: `Options for ${t.title}`,
    groups: [compact([
      !opts.playing && { label: 'Play next', icon: <I.PlayNext />, onSelect: () => void enqueue([t], true, artworkOf(t)) },
      { label: 'Add to queue', icon: <I.AddToQueue />, onSelect: () => void enqueue([t], false, artworkOf(t)) },
      opts.download && { label: 'Download', icon: <I.ArrowDown />, onSelect: opts.download },
    ])],
  }
}

/** A queue row: Play next moves it after the playing track. */
export function queueMenu(q: QueueItem): MenuSpec {
  const t = q.track
  const playNext = () => {
    const queue = store.get(queueAtom)
    const from = queue.findIndex((x) => x.key === q.key)
    const index = store.get(indexAtom)
    if (from < 0) return
    const to = from > index ? index + 1 : index
    engine.moveInQueue(from, to)
    showToast({ text: 'Playing next', artwork: artworkOf(t), undo: () => {
      const now = store.get(queueAtom).findIndex((x) => x.key === q.key)
      if (now >= 0) engine.moveInQueue(now, from)
    } })
  }
  return {
    label: `Options for ${t.title}`,
    groups: [
      [{ label: 'Play next', icon: <I.PlayNext />, onSelect: playNext }, playlistItems([t]), favouriteItem('track', t.id, t.favorited)],
      compact([{ label: 'Go to album', icon: <I.Albums />, onSelect: () => go(`/albums/${t.album.id}`) }, artistItem(mainArtists(t))]),
      compact([trackDetailsItem(t), analyseTrackItem(t)]),
      [{ label: 'Remove from queue', icon: <I.Trash />, destructive: true, onSelect: () => engine.removeFromQueue(q.key) }],
    ],
  }
}

/** The menu of 2 or more picked rows (right-click on a picked row). */
export function selectionMenu(tracks: Track[]): MenuSpec {
  return {
    label: `Options for ${tracks.length} tracks`,
    groups: [
      [{ label: `${tracks.length} tracks`, header: true },
        { label: 'Play next', icon: <I.PlayNext />, onSelect: () => void enqueue(tracks, true, undefined, true) },
        { label: 'Add to queue', icon: <I.AddToQueue />, onSelect: () => void enqueue(tracks, false, undefined, true) },
        playlistItems(tracks)],
      compact([editTagsItem(tracks)]),
    ],
  }
}

export function albumMenu(a: SimpleAlbum): MenuSpec {
  const load = () => albumTracks(a.id)
  return {
    label: `Options for ${a.name}`,
    groups: [
      [
        { label: 'Play next', icon: <I.PlayNext />, onSelect: () => void enqueue(load, true, a.artworks) },
        { label: 'Add to queue', icon: <I.AddToQueue />, onSelect: () => void enqueue(load, false, a.artworks) },
        playlistItems(load),
        favouriteItem('album', a.id, a.favorited),
      ],
      compact([!isCompilation(a) && artistItem(a.artists)]),
      compact([store.get(userAtom)?.role === 'Admin' && a.name !== unknownAlbum && { label: 'Share album', icon: <I.Link />, onSelect: () => store.set(sharingAtom, a) }, editTagsItem(load, a.name, a.artworks), canAnalyseAlbum() && { label: 'Analyse again', icon: <I.Waveform />, onSelect: () => void analyseAlbum(a) }]),
    ],
  }
}

export function artistMenu(a: { id: string; name: string; favorited: boolean }): MenuSpec {
  const load = () => artistTracks(a.id)
  return {
    label: `Options for ${a.name}`,
    groups: [
      [
        { label: 'Play next', icon: <I.PlayNext />, onSelect: () => void enqueue(load, true) },
        { label: 'Add to queue', icon: <I.AddToQueue />, onSelect: () => void enqueue(load, false) },
        favouriteItem('artist', a.id, a.favorited),
      ],
      compact([
        // Admins only, last.
        store.get(userAtom)?.role === 'Admin' && { label: 'Merge with…', icon: <I.Merge />, onSelect: () => openMerge({ kind: 'pick', artist: { id: a.id, name: a.name } }) },
      ]),
    ],
  }
}

export function playlistMenu(p: Pick<PlaylistSummary, 'id' | 'name' | 'artworks'> & { trackCount?: number }): MenuSpec {
  const load = async () => (await get(api.GET('/api/playlists/{playlistId}', { params: { path: { playlistId: p.id } } })))
    .tracks.sort((x, y) => x.position - y.position).map((x) => x.track)
  return {
    label: `Options for ${p.name}`,
    groups: [
      compact([
        { label: 'Rename', icon: <I.Pencil />, onSelect: () => openDialog({ kind: 'rename', playlist: p }) },
        // Hidden while the playlist is empty.
        p.trackCount !== 0 && { label: 'Add to queue', icon: <I.AddToQueue />, onSelect: () => void enqueue(load, false, p.artworks.find((x) => x.small)) },
      ]),
      compact([p.trackCount !== 0 && editTagsItem(load, p.name, p.artworks.find((x) => x.small) ?? null)]),
      [{ label: 'Delete playlist', icon: <I.Trash />, destructive: true, onSelect: () => openDialog({ kind: 'delete', playlist: p }) }],
    ],
  }
}
