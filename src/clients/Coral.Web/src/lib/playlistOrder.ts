import { getDefaultStore } from 'jotai'
import { api, get, type Playlist } from '../api/client'
import { keys, playlistChanged, queryClient } from '../api/queries'
import * as engine from '../player/engine'
import { offlineAtom } from '../state/net'
import { showToast } from '../state/toast'

/** A playlist's rows in its order: its tracks, and the greyed ones that are gone. */
export const rowsOf = (p: Playlist) => [...p.tracks, ...p.gone].sort((a, b) => a.position - b.position)
export const entriesOf = (p: Playlist) => [...p.tracks].sort((a, b) => a.position - b.position)

interface Move { entryId: string; title: string; position: number }
/** The moves of a playlist that aren't saved yet, and the playlist as the server last sent it. */
const saves = new Map<string, { moves: Move[]; saved: Playlist }>()

/**
 * Moves an entry to the place `to` gives for its place now: at once on the page and in the queue that plays this playlist,
 * then on the server. Its place comes from the data: a second key press can be faster than the page draws the first move.
 */
export function moveInPlaylist(id: string, entryId: string, to: (from: number) => number) {
  const p = queryClient.getQueryData<Playlist>(keys.playlist(id))
  if (!p) return
  const rows = rowsOf(p)
  const from = rows.findIndex((r) => r.id === entryId)
  const position = to(from)
  if (from < 0 || position < 0 || position >= rows.length || position === from) return
  if (getDefaultStore().get(offlineAtom)) return showToast({ text: 'Can’t reach the server.' })
  const [row] = rows.splice(from, 1)
  rows.splice(position, 0, row)
  const place = new Map(rows.map((r, i) => [r.id, i]))
  const placed = <T extends { id: string }>(some: T[]) => some.map((r) => ({ ...r, position: place.get(r.id)! }))
  show({ ...p, tracks: placed(p.tracks), gone: placed(p.gone) })

  const move = { entryId, title: 'track' in row ? row.track.title : row.title, position }
  const waiting = saves.get(id)
  if (waiting) waiting.moves.push(move)
  else {
    saves.set(id, { moves: [move], saved: p })
    void save(id)
  }
}

/** Saves the moves one after another. When one fails, the ones after it are dropped and the server's order comes back. */
async function save(id: string) {
  const s = saves.get(id)!
  let move = s.moves[0]
  try {
    while (s.moves.length) {
      move = s.moves.shift()!
      s.saved = await get(api.PUT('/api/playlists/{playlistId}/tracks/{playlistTrackId}/position', {
        params: { path: { playlistId: id, playlistTrackId: move.entryId } }, body: { position: move.position },
      }))
    }
  } catch (e) {
    console.warn('[playlist] move', e)
    showToast({ text: `Couldn’t move ${move.title}` })
  }
  saves.delete(id)
  show(s.saved)
  void playlistChanged(id)
}

/** Puts the playlist on its page. The queue follows only a new order: Up next may have been reordered by hand since. */
function show(p: Playlist) {
  const key = keys.playlist(p.id)
  const before = queryClient.getQueryData<Playlist>(key)
  // An answer on its way has the old order
  void queryClient.cancelQueries({ queryKey: key, exact: true })
  queryClient.setQueryData(key, p)
  const after = entriesOf(p)
  if (before && entriesOf(before).some((e, i) => e.id !== after[i]?.id)) engine.followPlaylist(p.id, entriesOf(before), after)
}
