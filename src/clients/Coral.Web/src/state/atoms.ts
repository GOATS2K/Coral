import { atom } from 'jotai'
import { atomWithStorage } from 'jotai/utils'
import type { SimpleAlbum, Track, User } from '../api/client'

// MARK: session and appearance

export const userAtom = atom<User | null | undefined>(undefined) // undefined: still checking
export const themeAtom = atomWithStorage<'system' | 'dark' | 'light'>('coral.theme', 'system')
export const systemDarkAtom = atom(true)
export const isLightAtom = atom((get) => {
  const t = get(themeAtom)
  return t === 'light' || (t === 'system' && !get(systemDarkAtom))
})

/** The search field's text. The field owns it while the user types, and the URL (/search?q=…) follows it (ui/SearchField). */
export const searchTextAtom = atom('')

/** Every album with its artwork, loaded once: tracks carry only their album's id, so rows look covers up here. */
export const albumsAtom = atom<Map<string, SimpleAlbum>>(new Map())

// MARK: player

export interface QueueItem {
  /** Unique per queue entry, so the same track can be queued twice. */
  key: string
  track: Track
  /** Added by autoplay (More like this), not by the user. */
  auto?: boolean
  /** Put in by Play next, Add to queue or a drop: it isn't one of the playlist's tracks when the playlist is reordered. Stays on this device. */
  added?: boolean
  /** Its entry in the playlist (playlistTrackId), once that was reordered: tells two copies of a track apart. Stays on this device. */
  entryId?: string
  /** The playlist it was queued from, for play logging. */
  playlistId?: string | null
  /** The track it was recommended from (a More like this click, autoplay or a radio), for play logging. */
  seedTrackId?: string | null
  /** The playlist it was suggested for (playlist recommendations), for play logging. Stays on this device. */
  seedPlaylistId?: string | null
}

/** Where the queue was started from: that page shows Pause on its accent pill while playing (iOS rule). */
export interface PlaybackContext {
  kind: 'album' | 'playlist' | 'artist' | 'search' | 'tracks' | 'favourites' | 'discography' | 'radio'
  id: string
  /** A radio's seed track title, for "Playing from <title> radio". */
  name?: string
}

export const queueAtom = atom<QueueItem[]>([])
export const indexAtom = atom(-1)
/** A track from More like this plays without joining the queue; when it ends the queue carries on. */
export const interludeAtom = atom<QueueItem | null>(null)
export const contextAtom = atom<PlaybackContext | null>(null)

export const currentAtom = atom<QueueItem | null>((get) => get(interludeAtom) ?? get(queueAtom)[get(indexAtom)] ?? null)

export const pausedAtom = atom(true)
export const bufferingAtom = atom(false)
export const positionAtom = atom(0)
export const durationAtom = atom(0)
/**
 * The loaded part of the track around the position, in seconds. `id` stays while the same part grows. Null: nothing is
 * loaded, or another device plays.
 */
export const loadedAtom = atom<{ id: number; start: number; end: number } | null>(null)
export const playerErrorAtom = atom<string | null>(null)
/** The playing track can't be played: its artist line says so, and the player skips it after 2 seconds. */
export const cantPlayAtom = atom(false)

/** Home's card for the first sound analysis appeared during this run (kept until no track waits). */
export const analysisNoticeShownAtom = atomWithStorage('coral.analysisNoticeShown', false)
/** Home's card for the first sound analysis was closed: it never shows again on this browser. */
export const analysisNoticeClosedAtom = atomWithStorage('coral.analysisNoticeClosed', false)
export const shuffleAtom = atomWithStorage('coral.shuffle', false)
export const repeatAtom = atomWithStorage<'off' | 'all' | 'one'>('coral.repeat', 'off')
/** This browser's own volume, kept for the next visit. */
export const savedVolumeAtom = atomWithStorage('coral.volume', 0.8)
/** Play on: the volume another player reports, while this browser mirrors it. Null while this browser plays. */
const mirroredVolumeAtom = atom<number | null>(null)
/**
 * The volume the slider shows: the mirrored one while another player plays, else this browser's own.
 * Writing it sets the mirrored volume (null shows the saved one again), so mirroring never changes the saved volume.
 */
export const volumeAtom = atom(
  (get) => get(mirroredVolumeAtom) ?? get(savedVolumeAtom),
  (_get, set, v: number | null) => set(mirroredVolumeAtom, v),
)
export const autoplayAtom = atomWithStorage('coral.autoplay', true)

export const nowPlayingOpenAtom = atomWithStorage('coral.nowPlayingOpen', false)
/** The sidebar's width (76: the narrow one) and Up next's, as the user dragged them. Kept per browser. */
export const sideWidthAtom = atomWithStorage('coral.sideWidth', 240, undefined, { getOnInit: true })
export const panelWidthAtom = atomWithStorage('coral.panelWidth', 360, undefined, { getOnInit: true })

/** More like this for the playing track. */
export const moreLikeThisAtom = atom<Track[]>([])
/** The track More like this was last loaded for: with no tracks, that one hasn't been analysed yet. */
export const moreLikeThisForAtom = atom<string | null>(null)


/** Library page settings (sort order, grid or list), kept per page. */
export type View = 'grid' | 'list'
export const albumsViewAtom = atomWithStorage<View>('coral.albums.view', 'grid')
export const albumsSortAtom = atomWithStorage('coral.albums.sort', 'added')
/** The artist page's discography: list (every release with its tracks, the default) or grid (covers, the compact view). */
export const artistViewAtom = atomWithStorage<View>('coral.artist.view', 'list')
export const discographySortAtom = atomWithStorage('coral.discography.sort', 'newest')
export const artistsSortAtom = atomWithStorage('coral.artists.sort', 'name')
export const mixesSortAtom = atomWithStorage('coral.mixes.sort', 'added')
export const tracksSortAtom = atomWithStorage('coral.tracks.sort', 'title')
export const playlistsSortAtom = atomWithStorage('coral.playlists.sort', 'changed')
/** One streaming quality on big screens: original, or AAC at a bitrate for lossless sources. */
export type StreamQuality = 'original' | '320' | '256' | '192' | '128'
export const streamQualityAtom = atomWithStorage<StreamQuality>('coral.streamQuality', 'original')
/** The time at the right end of the seek bar: what is left (-3:36) or the track's length (5:08). Kept per browser. */
export type SeekBarTime = 'remaining' | 'total'
export const seekBarTimeAtom = atomWithStorage<SeekBarTime>('coral.seekBarTime', 'remaining')
/** How keys show (track rows and Track details): Camelot ("8A") or traditional ("A minor"). Kept per browser. */
export type KeyNotation = 'camelot' | 'traditional'
export const keyNotationAtom = atomWithStorage<KeyNotation>('coral.keyNotation', 'camelot')
/** Key and BPM columns on wide track rows. Both off until the user turns them on in Settings. */
export const showKeyAtom = atomWithStorage('coral.showKey', false)
export const showBpmAtom = atomWithStorage('coral.showBpm', false)
