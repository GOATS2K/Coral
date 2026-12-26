import { atom, getDefaultStore } from 'jotai'
import type { Schemas } from '../api/client'
import { currentAtom, positionAtom } from './atoms'

/** A mix and its tracklist. */
export type Mix = Schemas['MixDto']
/** One line: a library track, a tune known by name only, or neither ("ID - ID"). */
export type Tune = Schemas['MixTuneDto']

/** The playing track's tracklist, when it is a mix with lines. The shell loads it once when the mix starts. */
export const playingMixAtom = atom<Mix | null>(null)

/** The playing mix when it has lines, for the player, its panel and the position bar. The atom above follows a moment late. */
export const shownMixAtom = atom((get) => {
  const mix = get(playingMixAtom)
  return mix && mix.tunes.length > 0 && get(currentAtom)?.track.id === mix.track.id ? mix : null
})

/** Up next was picked in the panel beside the player, for this mix. The next mix starts with its tracklist. */
export const upNextPickedAtom = atom<string | null>(null)

/** The tune at a position. One played over it ("w/") doesn't take its place. */
export const tuneAt = (tunes: Tune[], position: number) => tunes.filter((t) => !t.over && t.start <= position).at(-1) ?? null

/** The tune of the moment, while a mix plays. */
export const tuneNowAtom = atom((get) => {
  const mix = get(shownMixAtom)
  return mix && tuneAt(mix.tunes, get(positionAtom) + 0.5)
})

export const tuneTitle = (t: Tune) => t.track?.title ?? t.title ?? 'ID - ID'
export const tuneArtist = (t: Tune) => t.track ? t.track.artists.filter((a) => a.role === 'Main').map((a) => a.name).join(', ') : t.artist ?? ''

/** The tunes Coral or a user named, and the ones Coral isn't sure of: those are never counted as known. */
export const knownTunes = (tunes: Tune[]) => tunes.filter((t) => t.title && !t.maybe).length
export const maybeTunes = (tunes: Tune[]) => tunes.filter((t) => t.title && t.maybe).length

/** What the searches found that ended while the app is open, by the mix's track, until the user has seen it. */
export const foundMixesAtom = atom<Record<string, { known: number; maybe: number; total: number }>>({})

export const foundText = (found: { known: number; maybe: number; total: number }[]) => {
  const sum = (key: 'known' | 'maybe' | 'total') => found.reduce((n, f) => n + f[key], 0)
  const [known, maybe, total] = [sum('known'), sum('maybe'), sum('total')]
  if (known + maybe === 0) return 'No tracks found'
  return `${known} of ${total} ${total === 1 ? 'track' : 'tracks'} found${maybe ? `, ${maybe} maybe` : ''}`
}

/** Where the tunes begin. A tune played over another ("w/") is no step of its own. */
export const tuneStarts = (tunes: Tune[]) => tunes.filter((t) => !t.over).map((t) => t.start)

/**
 * Skip in a mix goes from tune to tune. Next: the next tune's start. Previous: this tune's start, or the one before in
 * its first 3 seconds, as for tracks. Null outside a mix, and past its first or last tune: then the queue moves.
 */
export function skipTo(position: number, step: 1 | -1) {
  const mix = getDefaultStore().get(shownMixAtom)
  if (!mix) return null
  const starts = tuneStarts(mix.tunes)
  if (step > 0) return starts.find((s) => s > position + 0.5) ?? null
  const now = starts.findLastIndex((s) => s <= position)
  return (position - starts[now] >= 3 ? starts[now] : starts[now - 1]) ?? null
}
