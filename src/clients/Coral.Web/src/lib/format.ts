export function duration(seconds: number) {
  const s = Math.max(0, Math.floor(seconds))
  const h = Math.floor(s / 3600)
  const m = Math.floor((s % 3600) / 60)
  const r = String(s % 60).padStart(2, '0')
  return h ? `${h}:${String(m).padStart(2, '0')}:${r}` : `${m}:${r}`
}

/** Room beside the seek bar for the longest time of a track this long, in px: -9:59, -59:59, -9:59:59 or -99:59:59. */
export function timeWidth(length: number) {
  if (length >= 36_000) return 60
  if (length >= 3600) return 52
  return length >= 600 ? 44 : 36
}

/** "24 sec", "39 min", "1 h 15 min", "2 h": rounded down, never "0 min". */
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

/** The indexer's Various Artists test (AlbumIdentity.IsVariousArtists): not a real artist. */
export function isVariousArtists(name: string | null | undefined) {
  return ['various artists', 'various', 'va'].includes(name?.trim().toLowerCase() ?? '')
}

/** A compilation: typed so, or more than 3 album artists. It reads "Various Artists" and has no Go to Artist. */
export function isCompilation(a: { type?: string | null; artists: unknown[] }) {
  return a.type === 'Compilation' || a.artists.length > 3
}

/** Compilations read "Various Artists", title-cased. */
export function artistLine(artists: { name: string }[], type?: string | null) {
  if (isCompilation({ type, artists })) return 'Various Artists'
  return artists.map((a) => a.name).join(', ')
}

/** "A", "A & B", "A, B & C": an album's artist line ("Lenzman & Children of Zeus"). */
export const andList = (names: string[]) => names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} & ${names[names.length - 1]}`
