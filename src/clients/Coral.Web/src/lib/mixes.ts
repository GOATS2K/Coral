import { useQuery } from '@tanstack/react-query'
import { getDefaultStore, useSetAtom, useAtomValue } from 'jotai'
import { createElement, useEffect, useRef } from 'react'
import { api, APIError, get, type Schemas, type Track } from '../api/client'
import { keys, mixesChanged, queryClient } from '../api/queries'
import { currentAtom } from '../state/atoms'
import { showToast } from '../state/toast'
import { foundMixesAtom, foundText, knownTunes, maybeTunes, playingMixAtom, type Mix, type Tune } from '../state/tracklist'
import { Waveform } from '../ui/icons'
import { useServer } from './hooks'
import { go } from './nav'
import { byRelease } from './releaseOrder'

/** Longer tracks can get a tracklist: the server takes the others for tunes. */
const minDuration = 15 * 60

const path = (trackId: string) => ({ params: { path: { trackId } } })
const loadMixes = async () => get(api.GET('/api/mixes'))
const loadMix = async (id: string) => get(api.GET('/api/mixes/{trackId}', path(id)))

/** The mixes and the offers: loaded once after sign-in, and again when the server tells of a change. */
export const useMixes = () => useQuery({ queryKey: keys.mixes, queryFn: loadMixes }).data

/** Every track in Mixes, longest first. */
export const useMixTracks = () => useQuery({
  queryKey: [...keys.mixes, 'tracks'],
  queryFn: async () => {
    const all: Schemas['TrackDto'][] = []
    for (;;) {
      const page = await get(api.GET('/api/mixes/tracks', { params: { query: { offset: all.length, limit: 600 } } }))
      all.push(...page.tracks)
      if (!page.tracks.length || all.length >= page.total) return all
    }
  },
})

const byText = (a = '', b = '') => a.localeCompare(b, undefined, { sensitivity: 'base', numeric: true })
/** Sorts of the Mixes page and of a discography. 'length' is the server's order. */
export function sortMixes(mixes: Schemas['TrackDto'][], sort: string) {
  if (sort === 'length') return mixes
  return [...mixes].sort(sort === 'title' ? (a, b) => byText(a.title, b.title)
    : sort === 'artist' ? (a, b) => byText(a.artists[0]?.name, b.artists[0]?.name) || byText(a.title, b.title)
      : sort === 'newest' || sort === 'oldest' ? (a, b) => byRelease(sort === 'newest')(a.album, b.album)
        : (a, b) => b.album.createdAt.localeCompare(a.album.createdAt))
}

export function useMix(id: string) {
  const learning = useQuery<Mix>({ queryKey: keys.mix(id), queryFn: () => loadMix(id), enabled: false }).data?.state === 'Learning'
  // The hub tells of every change but the count of a library being learned.
  return useServer<Mix>(keys.mix(id), () => loadMix(id), { refetchInterval: learning ? 5000 : false })
}

/** The shell keeps the playing mix's tracklist in the player: it is loaded once, and nothing is looked up while it plays. */
export function usePlayingMix() {
  const mixes = useMixes()
  const id = useAtomValue(currentAtom)?.track.id ?? ''
  const isMix = !!mixes?.mixes.some((m) => m.trackId === id)
  const { data } = useQuery({ queryKey: keys.mix(id), queryFn: () => loadMix(id), enabled: isMix })
  const set = useSetAtom(playingMixAtom)
  useEffect(() => set(isMix && data ? data : null), [set, isMix, data])
}

/** The hub: the search of a mix moved on. */
export const mixMoved = (trackId: string, progress: Schemas['MixProgressDto']) => queryClient.setQueryData<Schemas['MixListDto']>(keys.mixes, (list) =>
  list && { ...list, mixes: list.mixes.map((m) => m.trackId === trackId && m.state === 'Searching' ? { ...m, progress } : m) })

/** The shell keeps what the searches found that end while the app is open. */
export function useFoundMixes() {
  const mixes = useMixes()?.mixes
  const searching = useRef<string[]>([])
  useEffect(() => {
    if (!mixes) return
    const ended = mixes.filter((m) => m.state === 'Ready' && searching.current.includes(m.trackId))
    searching.current = mixes.filter((m) => m.state === 'Searching').map((m) => m.trackId)
    hideFound(searching.current)
    ended.forEach((m) => void searchEnded(m.trackId))
  }, [mixes])
}

/** The album's card tells what was found. Where that isn't open, a toast does; the mix's own page shows the tracks. */
async function searchEnded(id: string) {
  try {
    const mix = await loadMix(id)
    if (location.pathname === `/mixes/${id}`) return
    const found = { known: knownTunes(mix.tunes), maybe: maybeTunes(mix.tunes), total: mix.tunes.length }
    getDefaultStore().set(foundMixesAtom, (all) => ({ ...all, [id]: found }))
    if (location.pathname === `/albums/${mix.track.album.id}`) return
    showToast({ text: `Scan complete. ${foundText([found])}`, detail: mix.track.title, icon: createElement(Waveform, { size: 20 }), action: { label: 'Go to tracklist', onClick: () => go(`/mixes/${id}`) } })
  } catch (e) { console.warn('[mixes] what was found', e) }
}

/** The user saw it, or Coral looks again. */
export const hideFound = (ids: string[]) => getDefaultStore().set(foundMixesAtom, (all) =>
  ids.some((id) => id in all) ? Object.fromEntries(Object.entries(all).filter(([id]) => !ids.includes(id))) : all)

export const hasTracklist = (t: Track) =>
  !!queryClient.getQueryData<Schemas['MixListDto']>(keys.mixes)?.mixes.some((m) => m.trackId === t.id)
export const inMixes = (t: Track) => !!queryClient.getQueryData<Schemas['MixListDto']>(keys.mixes)?.inMixes.includes(t.id)
export const canHaveTracklist = (t: Track) => t.durationInSeconds > minDuration

const failed = (text: string) => (e: unknown) => {
  console.warn('[mixes]', e)
  showToast({ text })
}
const saveFailed = failed('Couldn’t save the tracklist. Try again.')

/** Puts a track in Mixes or takes it out, with Undo. Its tracklist stays stored. */
export async function markMix(t: Track, isMix: boolean, undo = false) {
  try {
    await get(api.PUT('/api/mixes/tracks', { body: { trackIds: [t.id], isMix } }))
    void mixesChanged(t.id)
    if (!undo) showToast({ text: isMix ? 'Added to Mixes' : 'Removed from Mixes', undo: () => void markMix(t, !isMix, true) })
  } catch (e) { failed('Can’t change Mixes. Try again.')(e) }
}

/** Coral looks for the tunes. One mix opens its page, where the work shows. */
export async function makeTracklists(tracks: Track[]) {
  try {
    await get(api.POST('/api/mixes', { body: tracks.map((t) => t.id) }))
    await mixesChanged()
    if (tracks.length === 1) go(`/mixes/${tracks[0].id}`)
    else showToast({ text: `Finding the tracks in ${tracks.length} mixes` })
  } catch (e) { saveFailed(e) }
}

/** The × on the offer: it doesn't come back for these tracks. */
export async function hideOffer(tracks: Track[]) {
  try {
    await Promise.all(tracks.map((t) => get(api.DELETE('/api/mixes/{trackId}', path(t.id)))))
    void mixesChanged()
    showToast({ text: 'Hidden', undo: () => void Promise.all(tracks.map((t) => get(api.POST('/api/mixes/{trackId}/offer', path(t.id))))).then(() => mixesChanged(), saveFailed) })
  } catch (e) { saveFailed(e) }
}

export async function findAgain(mix: Track) {
  try {
    await get(api.POST('/api/mixes/{trackId}/find', path(mix.id)))
    void mixesChanged(mix.id)
  } catch (e) { saveFailed(e) }
}

export async function removeTracklist(mix: Track) {
  try {
    await get(api.DELETE('/api/mixes/{trackId}', path(mix.id)))
    go(`/albums/${mix.album.id}`)
    void mixesChanged(mix.id)
    // The server kept the lines
    showToast({ text: 'Tracklist removed', undo: () => void get(api.POST('/api/mixes', { body: [mix.id] })).then(() => mixesChanged(mix.id), saveFailed) })
  } catch (e) { saveFailed(e) }
}

/** A line the server hasn't seen has an id of its own until it is saved. */
const unsaved = 'new-'
let unsavedIds = 0
export const asNew = (t: Tune): Tune => ({ ...t, id: `${unsaved}${++unsavedIds}` })

const sent = (t: Tune): Schemas['MixTuneUpdateDto'] => ({
  id: t.id.startsWith(unsaved) ? null : t.id, start: t.start, trackId: t.track?.id ?? null, artist: t.artist, title: t.title,
  maybe: t.maybe, over: t.over, byUser: t.byUser, matches: t.matches.map((m) => m.id),
})

/** A new line: "ID - ID" until it gets a name. */
export const newTune = (start: number) => asNew({ id: '', start, end: start, track: undefined, artist: null, title: null, maybe: false, over: false, byUser: false, matches: [] })

export type Saved = 'saved' | 'changed' | 'failed'
/** One save after another: each edit starts from the list the one before left. */
let last: Promise<unknown> = Promise.resolve()

const tracklistChanged = 'The tracklist changed. Try again.'

/**
 * Saves the lines `edit` makes, with Undo. The change shows at once and goes back when the save fails.
 * `edit` gives null when its line is gone (a search or another device replaced it): then nothing is saved.
 */
export function editTunes(mixId: string, edit: (tunes: Tune[]) => Tune[] | null, text: string, quiet = false): Promise<Saved> {
  const run = async (): Promise<Saved> => {
    const before = queryClient.getQueryData<Mix>(keys.mix(mixId))
    if (!before) return 'failed'
    const tunes = edit(before.tunes)
    if (!tunes) {
      if (!quiet) showToast({ text: tracklistChanged })
      return 'changed'
    }
    const saved = await put(before, { tunes }, quiet)
    if (saved === 'saved') {
      const { revision } = queryClient.getQueryData<Mix>(keys.mix(mixId))!
      showToast({ text, undo: () => {
        const putBack = () => {
          const now = queryClient.getQueryData<Mix>(keys.mix(mixId))
          // Only the list this edit left is put back: a change made since, here or on another device, stays
          return now && put({ ...now, revision }, { tunes: before.tunes, undo: true, edited: before.edited })
        }
        last = last.then(putBack, putBack)
      } })
    }
    return saved
  }
  // Whatever the save before did, this one starts
  const result = last.then(run, run)
  last = result
  return result
}

async function put(mix: Mix, to: { tunes: Tune[]; undo?: boolean; edited?: boolean }, quiet = false): Promise<Saved> {
  const key = keys.mix(mix.track.id)
  const tunes = [...to.tunes].sort((a, b) => a.start - b.start)
  await queryClient.cancelQueries({ queryKey: key })
  queryClient.setQueryData<Mix>(key, { ...mix, tunes })
  try {
    queryClient.setQueryData<Mix>(key, await get(api.PUT('/api/mixes/{trackId}/tunes', {
      ...path(mix.track.id), body: { revision: mix.revision, undo: to.undo ?? false, edited: to.edited ?? true, tunes: tunes.map(sent) },
    })))
    return 'saved'
  } catch (e) {
    queryClient.setQueryData<Mix>(key, mix)
    await queryClient.invalidateQueries({ queryKey: key })
    const changed = e instanceof APIError && e.status === 409
    if (!quiet) (!changed ? saveFailed : failed(to.undo ? 'Couldn’t undo. The tracklist changed.' : tracklistChanged))(e)
    return changed ? 'changed' : 'failed'
  }
}

/** Reads pasted text on the server, which knows the format and the library. */
export const readTracklist = (mixId: string, text: string) =>
  get(api.POST('/api/mixes/{trackId}/import', { ...path(mixId), body: { text } }))
export const loadTracklistText = async (mixId: string) => (await get(api.GET('/api/mixes/{trackId}/text', path(mixId)))).text
