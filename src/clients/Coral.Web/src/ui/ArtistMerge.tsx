import { useAtom } from 'jotai'
import { useEffect, useState } from 'react'
import { api, APIError, get, type Schemas } from '../api/client'
import { plural } from '../lib/format'
import { useServer } from '../lib/hooks'
import { keys } from '../api/queries'
import { splitAgain, unmerge } from '../lib/artistNames'
import { artistNamesChanged, mergeRequestAtom, type ArtistListItem, type CoCredit } from '../state/artistNames'
import { showToast } from '../state/toast'
import { Dialog } from './Dialog'
import * as I from './icons'

/** Artist names (admin only): Merge with…, Merge N artists, and Make one artist. One dialog at a time. */
export function ArtistMergeDialogs() {
  const [r, setR] = useAtom(mergeRequestAtom)
  if (!r) return null
  const close = () => setR(null)
  // Keyed so a new request starts with fresh state.
  if (r.kind === 'pick') return <MergeWizard key={r.artist?.id ?? 'new'} artist={r.artist} onClose={close} />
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
      const mergeIds = sorted.filter((a) => a.id !== kept.id).map((a) => a.id)
      const res = await get(api.POST('/api/artists/merge', { body: { keepId: kept.id, mergeIds } }))
      artistNamesChanged(mergeIds)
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
            <span className="rel num">{plural(a.releaseCount, 'release')}</span>
          </label>
        ))}
      </div>
      <p className="dlg-body">{total === 1 ? '1 release moves' : `All ${plural(total, 'release')} move`} to {kept.name}. You can undo this in Manage artists.</p>
      {error && <p className="dlg-note error" role="alert">{error}</p>}
    </Dialog>
  )
}

/**
 * The merge wizard: tick artists, choose the name to keep,
 * review the releases that change, then Merge. Opened from Merge with… with that artist ticked, or from Manage artists'
 * "+ Merge other artists…" with nothing ticked.
 */
function MergeWizard({ artist, onClose }: { artist?: { id: string; name: string }; onClose: () => void }) {
  const [step, setStep] = useState<1 | 2 | 3>(1)
  const [query, setQuery] = useState(artist?.name ?? '')
  const [results, setResults] = useState<ArtistListItem[]>([])
  // Ticked artists, in the order ticked; they stay ticked when the search changes.
  const [ticked, setTicked] = useState<ArtistListItem[]>(artist ? [{ id: artist.id, name: artist.name, favorited: false, releaseCount: 0 }] : [])
  const [keep, setKeep] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)

  useEffect(() => {
    const q = query.trim()
    if (!q) return
    const ctrl = new AbortController()
    const t = setTimeout(() => {
      get(api.GET('/api/artists', { params: { query: { search: q, limit: 8 } }, signal: ctrl.signal }))
        .then((r) => {
          setResults(r.data)
          // The menu's artist has no release count; take it from the list when it shows up.
          setTicked((cur) => cur.map((a) => r.data.find((f) => f.id === a.id) ?? a))
        })
        .catch((e) => { if (!ctrl.signal.aborted) console.warn('[artist merge] search', e) })
    }, 150)
    return () => { clearTimeout(t); ctrl.abort() }
  }, [query])
  const shown = query.trim() ? results : []

  const toggle = (a: ArtistListItem) =>
    setTicked((cur) => cur.some((t) => t.id === a.id) ? cur.filter((t) => t.id !== a.id) : [...cur, a])
  const byReleases = [...ticked].sort((a, b) => b.releaseCount - a.releaseCount)
  const kept = byReleases.find((a) => a.id === keep) ?? byReleases[0]

  const merge = async () => {
    setBusy(true)
    setError(null)
    try {
      const mergeIds = ticked.filter((a) => a.id !== kept.id).map((a) => a.id)
      const res = await get(api.POST('/api/artists/merge', { body: { keepId: kept.id, mergeIds } }))
      artistNamesChanged(mergeIds)
      onClose()
      showToast({ text: `Merged into ${res.artist.name}`, undo: undoing(() => unmerge(res.mergeId)) })
    } catch (e) {
      console.warn('[artist merge] merge', e)
      setError(e instanceof APIError ? e.message : 'Couldn’t merge these artists.')
      setBusy(false)
    }
  }

  if (step === 1) return (
    <Dialog className="wizard" step="Step 1 of 3" title="Choose artists to merge" confirm="Next" confirmDisabled={ticked.length < 2}
      aside={`${plural(ticked.length, 'artist')} chosen`} onCancel={onClose} onConfirm={() => { setKeep(byReleases[0]?.id ?? null); setStep(2) }}>
      <p className="dlg-body">Search for artists. Tick the ones to merge.</p>
      <input className="field dlg-search" type="search" aria-label="Search artists" placeholder="Search artists" value={query}
        onChange={(e) => setQuery(e.target.value)} />
      {shown.length > 0 && (
        <div className="dlg-choices picks" role="group" aria-label="Artists">
          {shown.map((a) => (
            <label key={a.id} className="dlg-choice">
              <input type="checkbox" checked={ticked.some((t) => t.id === a.id)} onChange={() => toggle(a)} />
              <span className="person" aria-hidden="true"><I.Person size={14} /></span>
              <span className="ell">{a.name}</span>
              <span className="rel num">{plural(a.releaseCount, 'release')}</span>
            </label>
          ))}
        </div>
      )}
    </Dialog>
  )

  if (step === 2) return (
    <Dialog className="wizard" step="Step 2 of 3" title="Choose the name to keep" confirm="Next"
      onCancel={onClose} onBack={() => setStep(1)} onConfirm={() => setStep(3)}>
      <p className="dlg-body">The merged artist gets this name.</p>
      <div role="radiogroup" aria-label="Name to keep" className="dlg-choices wiz-names">
        {byReleases.map((a) => (
          <label key={a.id} className={`dlg-choice${a.id === kept.id ? ' on' : ''}`}>
            <input type="radio" name="keep" checked={a.id === kept.id} onChange={() => setKeep(a.id)} />
            <span className="ell">{a.name}</span>
            <span className="rel num">{plural(a.releaseCount, 'release')}</span>
          </label>
        ))}
      </div>
    </Dialog>
  )

  return (
    <Dialog className="wizard" step="Step 3 of 3" title={`Merge into ${kept.name}`} confirm="Merge" busy={busy}
      onCancel={onClose} onBack={() => setStep(2)} onConfirm={() => void merge()}>
      <MergePreview keep={kept} merge={ticked.filter((a) => a.id !== kept.id)} />
      {error && <p className="dlg-note error" role="alert">{error}</p>}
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
  const solo = suggestion?.artists.map((a) => a.name) ?? []
  const other = suggestion?.otherSpelling

  const save = async () => {
    if (!n) return
    setBusy(true)
    setError(null)
    setNoTags(false)
    try {
      const res = await get(api.POST('/api/artists/no-split', { body: { name: n, mergeIds: other && alsoMerge ? [other.id] : undefined } }))
      artistNamesChanged(other && alsoMerge ? [other.id] : [])
      onClose()
      showToast({ text: `${res.artist.name} is one artist`, undo: undoing(() => splitAgain(res.ruleId)) })
    } catch (e) {
      console.warn('[artist names] never split', e)
      if (e instanceof APIError && e.status === 404) setNoTags(true)
      else setError(e instanceof APIError ? e.message : 'Couldn’t make this one artist.')
      setBusy(false)
    }
  }

  // Hidden while the name is empty.
  const body = !n ? null
    : suggestion
      ? `${plural(suggestion.sharedTrackCount, 'track')} ${suggestion.sharedTrackCount === 1 ? 'moves' : 'move'} to ${n}.${solo.length ? ` ${andList(solo)} ${solo.length === 1 ? 'keeps' : 'keep'} their solo tracks.` : ''}`
      : `Tracks tagged “${n}” will show as one artist.`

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
      {body && <p className="dlg-body join-body">{body}</p>}
      {error && <p className="dlg-note error" role="alert">{error}</p>}
    </Dialog>
  )
}

const releaseTypeName: Record<Schemas['AlbumType'], string> = { Album: 'Album', EP: 'EP', Single: 'Single', Compilation: 'Compilation', MiniAlbum: 'Mini album' }

/**
 * Wizard step 3: "M of N releases will change artist.", then two groups,
 * each newest first: "Changes artist" with "<old> → <kept>", and "No change · N" with nothing on the right.
 */
function MergePreview({ keep, merge }: { keep: ArtistListItem; merge: ArtistListItem[] }) {
  const mergeIds = merge.map((a) => a.id)
  const preview = useServer(keys.mergePreview(keep.id, mergeIds), () => get(api.POST('/api/artists/merge/preview', { body: { keepId: keep.id, mergeIds } })), { gcTime: 0 })
  const p = preview.data
  if (preview.error) return <p className="dlg-note error" role="alert">{preview.error}</p>
  if (!p) return <p className="dlg-body">Loading releases…</p>
  const changing = p.releases.filter((r) => r.changes)
  const same = p.releases.filter((r) => !r.changes)
  const row = (r: Schemas['MergePreviewReleaseDto']) => (
    <li key={r.id} className="wiz-rel">
      <span><b className="ell">{r.name}</b>
        <small>{[r.releaseYear, r.type && releaseTypeName[r.type], plural(r.trackCount, 'track')].filter(Boolean).join(' · ')}</small></span>
      {r.changes && <span className="change">{r.currentArtistName} → {p.keptName}</span>}
    </li>
  )
  return (
    <>
      <p className="dlg-body">{p.changingCount} of {plural(p.totalCount, 'release')} will change artist.</p>
      <div className="wiz-rels">
        {changing.length > 0 && <>
          <h3 className="wiz-group" id="wiz-changes">Changes artist</h3>
          <ul aria-labelledby="wiz-changes">{changing.map(row)}</ul>
        </>}
        {same.length > 0 && <>
          <h3 className="wiz-group" id="wiz-same">No change · {same.length}</h3>
          <ul aria-labelledby="wiz-same">{same.map(row)}</ul>
        </>}
      </div>
    </>
  )
}
