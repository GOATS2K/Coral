import { useAtom } from 'jotai'
import { useEffect, useState } from 'react'
import { api, APIError, get } from '../api/client'
import { plural } from '../lib/format'
import { useLoad } from '../lib/hooks'
import { splitAgain, unmerge } from '../lib/artistNames'
import { artistNamesChanged, mergeRequestAtom, openMerge, type ArtistListItem, type CoCredit } from '../state/artistNames'
import { showToast } from '../state/toast'
import { Dialog } from './Dialog'
import * as I from './icons'

/** Round W19 (admin only): Merge with…, Merge N artists, and Make one artist. One dialog at a time. */
export function ArtistMergeDialogs() {
  const [r, setR] = useAtom(mergeRequestAtom)
  if (!r) return null
  const close = () => setR(null)
  // Keyed so a new request starts with fresh state.
  if (r.kind === 'pick') return <PickDialog key={r.artist.id} artist={r.artist} onClose={close} />
  if (r.kind === 'merge') return <MergeDialog key={r.artists.map((a) => a.id).join()} artists={r.artists} onClose={close} />
  return <JoinDialog key={r.suggestion?.id ?? 'add'} suggestion={r.suggestion} onClose={close} />
}

const undoing = (work: () => Promise<void>) => () => { work().catch((e) => console.warn('[artist names] undo', e)) }

/** "Merge 3 artists": keep-the-name radios, most releases first and selected. */
function MergeDialog({ artists, onClose }: { artists: ArtistListItem[]; onClose: () => void }) {
  const sorted = [...artists].sort((a, b) => b.releaseCount - a.releaseCount)
  const [keep, setKeep] = useState(sorted[0]?.id)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const kept = sorted.find((a) => a.id === keep) ?? sorted[0]
  const total = sorted.reduce((s, a) => s + a.releaseCount, 0)

  const merge = async () => {
    setBusy(true)
    setError(null)
    try {
      const res = await get(api.POST('/api/artists/merge', { body: { keepId: kept.id, mergeIds: sorted.filter((a) => a.id !== kept.id).map((a) => a.id) } }))
      artistNamesChanged()
      onClose()
      showToast({ text: `Merged into ${res.artist.name}`, undo: undoing(() => unmerge(res.mergeId)) })
    } catch (e) {
      console.warn('[artist names] merge', e)
      setError(e instanceof APIError ? e.message : 'Couldn’t merge these artists.')
      setBusy(false)
    }
  }

  return (
    <Dialog title={`Merge ${plural(sorted.length, 'artist')}`} confirm="Merge" busy={busy} onCancel={onClose} onConfirm={() => void merge()}>
      <p className="dlg-label" id="keep-label">Keep the name</p>
      <div role="radiogroup" aria-labelledby="keep-label" className="dlg-choices">
        {sorted.map((a) => (
          <label key={a.id} className={`dlg-choice${a.id === kept.id ? ' on' : ''}`}>
            <input type="radio" name="keep" checked={a.id === kept.id} onChange={() => setKeep(a.id)} />
            <span className="ell">{a.name}</span>
            <span className="count num">{plural(a.releaseCount, 'release')}</span>
          </label>
        ))}
      </div>
      <p className="dlg-body">All {plural(total, 'release')} will be under {kept.name}. Your music files aren’t changed, and you can unmerge in Settings.</p>
      {error && <p className="dlg-note error" role="alert">{error}</p>}
    </Dialog>
  )
}

/** "Merge <artist> with…": up to 8 matches (name or a merged-away spelling); Next opens the merge dialog for the two. */
function PickDialog({ artist, onClose }: { artist: { id: string; name: string }; onClose: () => void }) {
  const [query, setQuery] = useState('')
  const [picked, setPicked] = useState<ArtistListItem | null>(null)
  const [busy, setBusy] = useState(false)
  const [results, setResults] = useState<ArtistListItem[]>([])
  useEffect(() => {
    const q = query.trim()
    if (!q) return
    const ctrl = new AbortController()
    const t = setTimeout(() => {
      get(api.GET('/api/artists', { params: { query: { search: q, limit: 9 } }, signal: ctrl.signal }))
        .then((r) => setResults(r.data.filter((a) => a.id !== artist.id).slice(0, 8)))
        .catch((e) => { if (!ctrl.signal.aborted) console.warn('[artist names] search', e) })
    }, 150)
    return () => { clearTimeout(t); ctrl.abort() }
  }, [query, artist.id])
  const shown = query.trim() ? results : []

  const next = async () => {
    if (!picked) return
    setBusy(true)
    // The menu's artist has no release count; the list endpoint gives it.
    let self: ArtistListItem = { id: artist.id, name: artist.name, favorited: false, releaseCount: 0 }
    try {
      const found = await get(api.GET('/api/artists', { params: { query: { search: artist.name, limit: 50 } } }))
      self = found.data.find((a) => a.id === artist.id) ?? self
    } catch (e) {
      console.warn('[artist names] look up', e)
    }
    openMerge({ kind: 'merge', artists: [self, picked] })
  }

  return (
    <Dialog title={`Merge ${artist.name} with…`} confirm="Next" confirmDisabled={!picked} busy={busy} onCancel={onClose} onConfirm={() => void next()}>
      <p className="dlg-body">Choose the artist that’s the same as {artist.name}. You pick the name to keep next.</p>
      <input className="field dlg-search" type="search" aria-label="Search artists" placeholder="Search artists" value={query}
        onChange={(e) => { setQuery(e.target.value); setPicked(null) }} />
      {shown.length > 0 && (
        <div role="listbox" aria-label="Artists" className="dlg-choices picks">
          {shown.map((a) => (
            <button type="button" role="option" aria-selected={picked?.id === a.id} key={a.id} className={`dlg-choice${picked?.id === a.id ? ' on' : ''}`}
              onClick={() => setPicked(a)}>
              <span className="person" aria-hidden="true"><I.Person size={14} /></span>
              <span className="ell">{a.name}</span>
              <span className="count num">{plural(a.releaseCount, 'release')}</span>
            </button>
          ))}
        </div>
      )}
    </Dialog>
  )
}

const andList = (names: string[]) => names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}`

/** "Make Pola & Bryson one artist" (a suggestion), or Add a name… (no count, no Also merge). */
function JoinDialog({ suggestion, onClose }: { suggestion?: CoCredit; onClose: () => void }) {
  const [name, setName] = useState(suggestion?.name ?? '')
  const [alsoMerge, setAlsoMerge] = useState(true)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [noTags, setNoTags] = useState(false)
  const n = name.trim()
  // The separate artists the tag was split into, for "Pola and Bryson keep their solo tracks."
  const solo = useLoad(async () => suggestion
    ? Promise.all(suggestion.artistIds.map(async (id) => (await get(api.GET('/api/artists/{artistId}', { params: { path: { artistId: id } } }))).name))
    : [], [suggestion?.id])
  const other = suggestion?.otherSpelling

  const save = async () => {
    if (!n) return
    setBusy(true)
    setError(null)
    setNoTags(false)
    try {
      const res = await get(api.POST('/api/artists/no-split', { body: { name: n, mergeIds: other && alsoMerge ? [other.id] : undefined } }))
      artistNamesChanged()
      onClose()
      showToast({ text: `${res.artist.name} is one artist`, undo: undoing(() => splitAgain(res.ruleId)) })
    } catch (e) {
      console.warn('[artist names] never split', e)
      if (e instanceof APIError && e.status === 404) setNoTags(true)
      else setError(e instanceof APIError ? e.message : 'Couldn’t make this one artist.')
      setBusy(false)
    }
  }

  const files = 'Your music files aren’t changed.'
  const body = !n ? files
    : suggestion
      ? `${plural(suggestion.sharedTrackCount, 'track')} move to ${n}, and tags reading “${n}” stay one artist on every rescan.${solo.data?.length ? ` ${andList(solo.data)} keep their solo tracks.` : ''} ${files}`
      : `Tags reading “${n}” stay one artist on every rescan. ${files}`

  return (
    <Dialog title={n ? `Make ${n} one artist` : 'Make one artist'} confirm="Make one artist" confirmDisabled={!n} busy={busy} onCancel={onClose} onConfirm={() => void save()}>
      <label className="dlg-label" htmlFor="join-name">Name</label>
      <input id="join-name" className={`field${noTags ? ' bad' : ''}`} value={name} aria-invalid={noTags || undefined} aria-describedby={noTags ? 'join-error' : undefined}
        onChange={(e) => { setName(e.target.value); setNoTags(false) }} />
      {noTags && <p className="dlg-note error" id="join-error" role="alert">No tracks have an artist tag containing “{n}”.</p>}
      {other && (
        <label className="dlg-check">
          <input type="checkbox" checked={alsoMerge} onChange={(e) => setAlsoMerge(e.target.checked)} />
          <span><b>Also merge “{other.name}”</b><span>Same duo, spelled differently · {plural(other.releaseCount, 'release')}</span></span>
        </label>
      )}
      <p className="dlg-body join-body">{body}</p>
      {error && <p className="dlg-note error" role="alert">{error}</p>}
    </Dialog>
  )
}
