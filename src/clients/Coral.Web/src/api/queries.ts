import { QueryClient, useQuery } from '@tanstack/react-query'
import { getDefaultStore } from 'jotai'
import { rememberAlbums } from '../lib/albums'
import { discographyPageSize } from '../lib/discography'
import { favouritesAtom } from '../lib/favourite'
import { albumsAtom } from '../state/atoms'
import type { ScanMoved } from '../lib/libraryHub'
import { api, APIError, get, type Album, type PlaylistSummary, type Schemas } from './client'

/**
 * The cache of server data. A page opened again shows its data at once and refreshes in the background after 30 s.
 * - retry off: a failed page shows its message with Try again at once, as before; net.ts pings while the server is away.
 * - refetchOnWindowFocus and refetchOnReconnect off: a tab switch would refetch every page (slow artist and track
 *   lists) and retry failed pages with no click. Changes made in this app invalidate what they change (see below).
 * - networkMode 'always': fetches run and fail as before, so the offline card and page errors still come.
 */
export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30_000,
      gcTime: 30 * 60_000,
      retry: false,
      refetchOnWindowFocus: false,
      refetchOnReconnect: false,
      networkMode: 'always',
    },
    mutations: { retry: false, networkMode: 'always' },
  },
})

// Vite's dev server: a hot update would run this module again with a second client next to the provider's one.
// Load the whole page again in its place, as remote/hub.ts does.
if (import.meta.hot) import.meta.hot.accept(() => location.reload())

/** Every query key. Library data lives under 'library', so a merge or a finished scan refreshes it with one call. */
export const keys = {
  library: ['library'] as const,
  artist: (id: string) => ['library', 'artist', id] as const,
  artistMostPlayed: (id: string) => ['library', 'artist', id, 'most-played'] as const,
  album: (id: string) => ['library', 'album', id] as const,
  /** One page of an artist's releases with their tracks (GET /api/artists/{id}/discography). */
  discography: (id: string, page: number) => ['library', 'artist', id, 'discography', page] as const,
  albumSimilar: (id: string) => ['library', 'album', id, 'similar'] as const,
  allAlbums: ['library', 'albums', 'all'] as const,
  recentlyAdded: ['library', 'albums', 'recently-added'] as const,
  history: ['library', 'history'] as const,
  mostPlayedAlbums: ['library', 'history', 'most-played-albums'] as const,
  newToYou: ['library', 'history', 'new-to-you'] as const,
  recent: ['library', 'history', 'recent'] as const,
  artists: ['library', 'artists'] as const,
  tracks: ['library', 'tracks'] as const,
  search: (q: string, filter: string) => ['library', 'search', q, filter] as const,
  quickSearch: (q: string) => ['library', 'quick-search', q] as const,
  favourites: ['library', 'favorites'] as const,
  favourite: (kind: 'tracks' | 'albums' | 'artists' | 'summary') => ['library', 'favorites', kind] as const,
  /** Under 'library': saving tags writes the file, so its size changes. */
  trackFile: (id: string) => ['library', 'track-file', id] as const,
  /** Under 'library': a scan can change the albums' names and covers. */
  sharedLinks: ['library', 'shared-links'] as const,
  sharedAlbum: (token: string) => ['shared-album', token] as const,
  playlists: ['playlists'] as const,
  playlist: (id?: string) => (id ? ['playlist', id] : ['playlist']) as readonly string[],
  /** Outside 'playlist': an add from the list keeps the list (its ✓ stays) until New recommendations. */
  playlistRecs: (id: string) => ['playlist-recs', id] as const,
  excluded: ['excluded-tracks'] as const,
  mixes: ['mixes'] as const,
  mix: (id: string) => ['mix', id] as const,
  artistNames: ['artist-names'] as const,
  mergePreview: (keep: string, merge: string[]) => ['merge-preview', keep, ...merge] as const,
  devices: ['devices'] as const,
  lastFm: ['last-fm'] as const,
  musicFolders: ['music-folders'] as const,
  folderRemoval: (id: string) => ['folder-removal', id] as const,
  folderCount: (path: string) => ['folder-count', path] as const,
  directories: (path: string) => ['directories', path] as const,
  soundAnalysis: ['sound-analysis'] as const,
  gpu: ['gpu'] as const,
  systemInfo: ['system-info'] as const,
  appVersion: ['app-version'] as const,
  serverVersion: ['server-version'] as const,
}

// MARK: shared loaders (one query, many pages)

/** The artist page, its discography and the album page's "More by" read this one query. */
export async function loadArtist(id: string) {
  const a = await get(api.GET('/api/artists/{artistId}', { params: { path: { artistId: id } } }))
  rememberAlbums([...a.releases, ...a.featuredIn, ...a.remixerIn, ...a.inCompilation])
  return a
}

/** False once the server has no discography request (an older server answers 404): each release then loads on its own. */
let discographyPages = true

/** One page of an artist's releases with their tracks; each album goes in the cache too. */
const discographyPage = (artistId: string, page: number) => queryClient.fetchQuery({
  queryKey: keys.discography(artistId, page),
  queryFn: async () => {
    const r = await get(api.GET('/api/artists/{artistId}/discography', {
      params: { path: { artistId }, query: { offset: page * discographyPageSize, limit: discographyPageSize } },
    }))
    rememberAlbums(r.data)
    for (const a of r.data) queryClient.setQueryData(keys.album(a.id), a)
    return r.data
  },
})

/** The artist page asks for its first releases' tracks beside the artist, so the first screen comes with one wait. */
export function prefetchDiscography(artistId: string) {
  if (discographyPages) discographyPage(artistId, 0).catch(() => undefined)
}

/**
 * One release of an artist's list with its tracks. It loads the whole page of releases the release is on, so the
 * releases near it come with the same request, and keeps each as its album. A page that fails (other than a 404) is
 * asked for again the next time; the release then loads on its own.
 */
export async function loadRelease(artistId: string, albumId: string, page: number): Promise<Album> {
  const releases: Album[] = !discographyPages ? [] : await discographyPage(artistId, page).catch((e: unknown) => {
    if (e instanceof APIError && e.status === 404) discographyPages = false
    return []
  })
  const found = releases.find((a) => a.id === albumId)
  if (found) return found
  // Not on that page (the library changed since the artist loaded, an older server, an error): the album on its own.
  const a = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId } } }))
  rememberAlbums([a])
  return a
}

export const loadPlaylists = async (): Promise<PlaylistSummary[]> => (await get(api.GET('/api/playlists'))) ?? []
export const loadMusicFolders = () => get(api.GET('/api/music-folders'))
export const loadSystemInfo = () => get(api.GET('/api/Onboarding/system-info'))
export const loadExcluded = async () => (await get(api.GET('/api/recommendations/excluded-tracks'))) ?? []

/** The sidebar's playlists (also Home, Playlists, the player and the menus). */
export function usePlaylists(enabled = true): PlaylistSummary[] {
  return useQuery({ queryKey: keys.playlists, queryFn: loadPlaylists, enabled }).data ?? []
}

/** For code outside React (menus): what the cache has now. */
export const cachedPlaylists = () => queryClient.getQueryData<PlaylistSummary[]>(keys.playlists) ?? []

// MARK: what each change refreshes. "Invalidate" refetches mounted queries now and the others on their next open.

const invalidate = (queryKey: readonly unknown[]) => queryClient.invalidateQueries({ queryKey })

/** Tags changed in the tag editor: every library page, and the playlists that show those tracks. */
export const invalidateLibrary = () => Promise.all([invalidate(keys.library), invalidate(keys.playlists)])

/** A heart changed: the favourites lists and their counts. */
export const favouritesChanged = () => invalidate(keys.favourites)
/** Folders were added or changed: their rows show at once, with their scan. */
export function foldersAdded(folders: Schemas['MusicFolderDto'][]) {
  const ids = new Set(folders.map((f) => f.id))
  queryClient.setQueryData<Schemas['MusicFolderDto'][]>(keys.musicFolders, (old) =>
    old && [...old.filter((f) => !ids.has(f.id)), ...folders].sort((a, b) => (a.path < b.path ? -1 : 1)))
  void foldersChanged()
}
/** Music folders and the GPU files' status (its held scans) after a folder was added or a GPU answer given. */
export const foldersChanged = () => Promise.all([invalidate(keys.musicFolders), invalidate(keys.gpu)])

/** A tracklist was made, changed or removed. No id: every mix (the hub was down). */
export const mixesChanged = (id?: string) => Promise.all([invalidate(keys.mixes), invalidate(id ? keys.mix(id) : ['mix'])])

/** A playlist changed (add, Undo, remove, rename, new, delete): the sidebar and the open playlist page. */
export const playlistChanged = (id?: string) => Promise.all([invalidate(keys.playlists), invalidate(keys.playlist(id)), invalidate(keys.recent)])

/**
 * Removes the cached data of something that is gone (a deleted playlist, a merged-away artist), so it does not show
 * from the cache later. A page that still shows it keeps it until it closes: removing an observed query makes the page
 * build a new one and fetch the gone id, which flashes an error.
 */
export function dropWhenUnobserved(queryKey: readonly unknown[]) {
  const cache = queryClient.getQueryCache()
  for (const query of cache.findAll({ queryKey })) {
    if (query.getObserversCount() === 0) { cache.remove(query); continue }
    const stop = cache.subscribe((e) => {
      if (e.query !== query) return
      if (e.type === 'removed') stop()
      else if (e.type === 'observerRemoved' && query.getObserversCount() === 0) { stop(); cache.remove(query) }
    })
  }
}

/** A playlist was deleted: the sidebar and Recent. Its own page is left first, then its data leaves the cache. */
export async function playlistDeleted(id: string) {
  await Promise.all([invalidate(keys.playlists), invalidate(keys.recent)])
  dropWhenUnobserved(keys.playlist(id))
}

/** A merge, an artist name rule or a finished scan: every library page. Merged-away artists leave the cache. */
export async function libraryChanged(goneArtistIds: string[] = []) {
  await Promise.all([invalidate(keys.library), invalidate(keys.artistNames)])
  for (const id of goneArtistIds) dropWhenUnobserved(keys.artist(id))
}

/** A scan or a removal finished: the library, playlists (their tracks come and go), the folders' counts and sound analysis. */
export const scanFinished = () => Promise.all([libraryChanged(), playlistChanged(), mixesChanged(), invalidate(keys.musicFolders), invalidate(keys.soundAnalysis)])

const batchRefresh = 3000
const savedScans = new Set<string>()
let lastBatch = { key: '', at: 0 }

/**
 * A scan moved on. A saved batch shows its albums on Home and reads the analysis status again, at most every 3 s; once
 * every track is saved (the analysis can take hours more), every library list refreshes once.
 */
export function scanMoved(scan: ScanMoved) {
  if (scan.indexingDone) {
    if (savedScans.has(scan.requestId)) return
    savedScans.add(scan.requestId)
    void scanFinished()
    return
  }
  const key = `${scan.requestId}:${scan.batchesSaved}`
  if (scan.batchesSaved === 0 || key === lastBatch.key || Date.now() - lastBatch.at < batchRefresh) return
  lastBatch = { key, at: Date.now() }
  void invalidate(keys.recentlyAdded)
  void invalidate(keys.soundAnalysis)
}

/** A play was logged: history goes stale but does not refetch, so Home does not reorder under the user. */
export function playLogged() {
  void queryClient.invalidateQueries({ queryKey: keys.history, refetchType: 'none' })
  void queryClient.invalidateQueries({ predicate: (q) => q.queryKey[0] === 'library' && q.queryKey[1] === 'artist' && q.queryKey[3] === 'most-played', refetchType: 'none' })
}

export const devicesChanged = () => invalidate(keys.devices)
/**
 * Hide or recommend again: the caller has set the list already (the server's answer is the same), so it only goes
 * stale and loads again on its next open. No request runs while the menu's change shows.
 */
export const excludedChanged = () => queryClient.invalidateQueries({ queryKey: keys.excluded, refetchType: 'none' })

/** Sign-out or a 401: nothing of this user stays for the next. */
export function clearUserData() {
  queryClient.clear()
  const store = getDefaultStore()
  store.set(albumsAtom, new Map())
  store.set(favouritesAtom, new Map())
}
