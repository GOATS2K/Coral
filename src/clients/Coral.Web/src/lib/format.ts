export function duration(seconds: number) {
  const s = Math.max(0, Math.floor(seconds))
  const h = Math.floor(s / 3600)
  const m = Math.floor((s % 3600) / 60)
  const r = String(s % 60).padStart(2, '0')
  return h ? `${h}:${String(m).padStart(2, '0')}:${r}` : `${m}:${r}`
}

/** "24 sec", "39 min", "1 h 15 min", "2 h": rounded down, never "0 min" (README daaac21, iOS final46). */
export function totalLength(seconds: number) {
  const s = Math.max(0, Math.floor(seconds))
  if (s < 60) return `${s} sec`
  const h = Math.floor(s / 3600)
  const m = Math.floor((s % 3600) / 60)
  if (!h) return `${m} min`
  return m ? `${h} h ${m} min` : `${h} h`
}

export function plural(n: number, one: string, many = `${one}s`) {
  return `${n.toLocaleString('en-GB')} ${n === 1 ? one : many}`
}

const albumTypes: Record<string, string> = { Single: 'Single', EP: 'EP', MiniAlbum: 'Mini album', Album: 'Album', Compilation: 'Compilation' }
export function albumType(t: string | undefined | null) {
  return albumTypes[t ?? 'Album'] ?? 'Album'
}

/** Card and row subtitles (iOS typeLabel): a mini album reads "EP", matching the Discography pill it sits under. */
export function kindLabel(t: string | undefined | null) {
  return t === 'MiniAlbum' ? 'EP' : albumType(t)
}

/** The indexer's Various Artists test (AlbumIdentity.IsVariousArtists): not a real artist (README fbac92c). */
export function isVariousArtists(name: string | null | undefined) {
  return ['various artists', 'various', 'va'].includes(name?.trim().toLowerCase() ?? '')
}

/** A compilation: typed so, or more than 3 album artists. It reads "Various Artists" and has no Go to Artist (README 1e0920a). */
export function isCompilation(a: { type?: string | null; artists: unknown[] }) {
  return a.type === 'Compilation' || a.artists.length > 3
}

/** Compilations read "Various Artists", title-cased (user ruling 2026-12-04). */
export function artistLine(artists: { name: string }[], type?: string | null) {
  if (isCompilation({ type, artists })) return 'Various Artists'
  return artists.map((a) => a.name).join(', ')
}
