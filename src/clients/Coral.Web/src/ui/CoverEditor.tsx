import { atom, getDefaultStore, useAtom, useAtomValue } from 'jotai'
import { useEffect, useRef, useState } from 'react'
import { api, get, type Album, type Artwork } from '../api/client'
import { userAtom } from '../state/atoms'
import { showToast } from '../state/toast'
import { errorText, folderOffered, notSaved, saveCover, savedToast, type SaveTo } from '../lib/tagEditing'
import { showNotSaved, tagEditorAtom } from '../state/tagEditor'
import { Cover } from './Cover'
import { Dialog } from './Dialog'
import * as I from './icons'

/** A cover picked but not saved yet. null: the cover is to be removed. */
interface NewCover { url: string; name: string; width: number; height: number; bytes: number }
type CoverChange = NewCover | null | undefined

/** The largest picture the server takes. */
const maxBytes = 15 * 1024 * 1024

/** Reads a dropped, pasted or picked file, or says why it can't be a cover. */
async function readCover(file: File): Promise<NewCover | string> {
  const url = URL.createObjectURL(file)
  const img = new Image()
  img.src = url
  try {
    await img.decode()
    if (file.size > maxBytes) {
      URL.revokeObjectURL(url)
      return 'This picture is too large.'
    }
    return { url, name: file.name, width: img.naturalWidth, height: img.naturalHeight, bytes: file.size }
  } catch {
    URL.revokeObjectURL(url)
    return 'This file is not a picture.'
  }
}

const imageOf = (d: DataTransfer | null): File | undefined => {
  const files: File[] = Array.from(d?.files ?? [])
  return files.find((f) => f.type.startsWith('image/')) ?? files[0]
}

/** While a dialog with a cover is open: a picture dropped anywhere in the window, or pasted, is the new cover. */
function useCoverDrop(take: (file: File) => void) {
  const [over, setOver] = useState(false)
  const latest = useRef(take)
  useEffect(() => { latest.current = take })
  useEffect(() => {
    let depth = 0
    const files = (e: DragEvent) => !!e.dataTransfer?.types.includes('Files')
    const enter = (e: DragEvent) => { if (files(e)) { depth++; setOver(true) } }
    const leave = (e: DragEvent) => { if (files(e) && --depth <= 0) { depth = 0; setOver(false) } }
    const move = (e: DragEvent) => { if (files(e)) { e.preventDefault(); e.dataTransfer!.dropEffect = 'copy' } }
    const drop = (e: DragEvent) => { if (!files(e)) return; e.preventDefault(); depth = 0; setOver(false); const f = imageOf(e.dataTransfer); if (f) latest.current(f) }
    const paste = (e: ClipboardEvent) => { const f = imageOf(e.clipboardData); if (f) { e.preventDefault(); latest.current(f) } }
    window.addEventListener('dragenter', enter)
    window.addEventListener('dragleave', leave)
    window.addEventListener('dragover', move)
    window.addEventListener('drop', drop)
    window.addEventListener('paste', paste)
    return () => {
      window.removeEventListener('dragenter', enter)
      window.removeEventListener('dragleave', leave)
      window.removeEventListener('dragover', move)
      window.removeEventListener('drop', drop)
      window.removeEventListener('paste', paste)
    }
  }, [])
  return over
}

const size = (bytes: number) => bytes >= 1e6 ? `${(bytes / 1e6).toFixed(1)} MB` : `${Math.max(1, Math.round(bytes / 1e3))} KB`

/** The cover, large. A click picks another picture, a drop replaces it. Under it: Replace and Remove, or what is new. */
function CoverPicker({ artwork, change, set, take, problem, over, edit = true }: {
  artwork?: Artwork | null; change: CoverChange; set: (c: CoverChange) => void; take: (file: File) => void; problem?: string; over: boolean; edit?: boolean
}) {
  const input = useRef<HTMLInputElement>(null)
  const has = change === undefined ? !!artwork : change !== null
  const art = change ? <img src={change.url} alt="New cover" className="cv-art" /> : <Cover artwork={change === null ? null : artwork} alt="Cover" size="original" className="cv-art" />
  if (!edit) return <div className="cv">{art}{problem && <span className="cv-new" role="alert">{problem}</span>}</div>
  return (
    <div className="cv">
      <button type="button" className={`cv-frame${over ? ' over' : ''}`} aria-label={has ? 'Replace the cover' : 'Add a cover'} onClick={() => input.current?.click()}>
        {art}
        <span className="cv-hint"><I.Pencil size={20} />{over ? 'Drop it here' : has ? 'Replace' : 'Add cover'}</span>
      </button>
      <input ref={input} type="file" accept="image/*" hidden data-no-focus="" onChange={(e) => { const f = e.target.files?.[0]; if (f) take(f); e.target.value = '' }} />
      <div className="cv-under">
        {problem && <span className="cv-new" role="alert">{problem}</span>}
        {change === undefined ? (
          <>
            <button type="button" className="pill small" onClick={() => input.current?.click()}>{has ? 'Replace' : 'Add cover'}</button>
            {has && <button type="button" className="pill small" onClick={() => set(null)}>Remove</button>}
          </>
        ) : (
          <>
            {!problem && <span className="cv-new num ell">{change ? `${change.width} × ${change.height} · ${size(change.bytes)}` : 'The cover will be removed.'}</span>}
            <button type="button" className="pill small" onClick={() => set(undefined)}>Undo</button>
          </>
        )}
      </div>
    </div>
  )
}

/**
 * The cover of an album: opened by a click on it, or by dropping a picture on it. Admins can replace it, always for
 * the whole album. fromTracks: how many of its tracks the tag editor has open; fewer than all says who gets the cover.
 * folder: the album is alone in its folder, so Folder is offered. problem: the album could not be read, so its cover
 * can only be looked at.
 */
interface CoverView { album: Pick<Album, 'id' | 'name' | 'artworks' | 'tracks'>; dropped?: File; fromTracks?: number; folder: boolean; problem?: string }
const coverViewAtom = atom<CoverView | null>(null)
export async function openCover(album: Album, from: { dropped?: File; fromTracks?: number } = {}) {
  const store = getDefaultStore()
  const admin = store.get(userAtom)?.role === 'Admin'
  store.set(coverViewAtom, { album, ...from, folder: admin && await folderOffered(album.id).catch(() => false) })
}

/** From the tag editor, over it: the cover of its files' album. An error shows here, as a toast would be behind the editor. */
export async function openEditorCover(albumId: string, name: string, artworks: Artwork | null | undefined, fromTracks: number) {
  try {
    await openCover(await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId } } })), { fromTracks })
  } catch (e) {
    getDefaultStore().set(coverViewAtom, { album: { id: albumId, name, artworks: artworks!, tracks: [] }, folder: false, problem: errorText(e, 'Coral could not open the cover.') })
  }
}

/** The tag editor under the cover view shows the new cover too. */
async function refreshEditorCover(albumId: string) {
  const store = getDefaultStore()
  if (store.get(tagEditorAtom)?.albumId !== albumId) return
  const { artworks } = await get(api.GET('/api/albums/{albumId}', { params: { path: { albumId } } }))
  store.set(tagEditorAtom, (r) => (r?.albumId === albumId ? { ...r, artwork: artworks } : r))
}

type SaveToControl = (value: SaveTo, onChange: (v: SaveTo) => void, folder: boolean) => React.ReactNode

export function CoverDialog({ saveTo }: { saveTo: SaveToControl }) {
  const [view, setView] = useAtom(coverViewAtom)
  return view ? <Open key={view.album.id} view={view} saveTo={saveTo} close={() => setView((v) => (v === view ? null : v))} /> : null
}

function Open({ view, saveTo, close }: { view: CoverView; saveTo: SaveToControl; close: () => void }) {
  const admin = useAtomValue(userAtom)?.role === 'Admin' && !view.problem
  const [change, set] = useState<CoverChange>()
  const [busy, setBusy] = useState(false)
  // Each time the dialog opens it starts at Files
  const [to, setTo] = useState<SaveTo>('files')
  const { album } = view
  const total = album.tracks.length
  const whole = admin && view.fromTracks !== undefined && view.fromTracks < total && <p className="cv-whole">This cover is for all {total} tracks.</p>
  const [problem, setProblem] = useState(view.problem)
  // In the dialog: a toast would be behind it
  const take = (file: File) => {
    if (admin) void readCover(file).then((c) => { setProblem(typeof c === 'string' ? c : undefined); if (typeof c !== 'string') set(c) })
  }
  const pick = (c: CoverChange) => { setProblem(undefined); set(c) }
  const over = useCoverDrop(take)
  const { dropped } = view
  useEffect(() => { if (dropped) take(dropped) }, [dropped]) // eslint-disable-line react-hooks/exhaustive-deps -- once per dropped file
  if (change === undefined) {
    return (
      <Dialog title={album.name} className="cover-view" onClose={close} onCancel={close}>
        {whole}
        <CoverPicker artwork={album.artworks} change={change} set={pick} take={take} problem={problem} over={admin && over} edit={admin} />
      </Dialog>
    )
  }
  const save = async () => {
    setBusy(true)
    try {
      const picture = change ? await (await fetch(change.url)).blob() : null
      const result = await saveCover(album.id, picture, to)
      savedToast(result, 'cover')
      const failed = notSaved(result)
      if (failed.length) {
        showNotSaved({ results: failed, saved: result.saved, saveInCoral: async (trackIds) => { savedToast(await saveCover(album.id, picture, 'coral', { trackIds, saveId: result.saveId }), 'cover'); void refreshEditorCover(album.id) } })
      }
      void refreshEditorCover(album.id)
      close()
    } catch (e) {
      const text = errorText(e, 'Coral could not save the cover.')
      // Closed while it saved: the dialog can't say it any more
      if (getDefaultStore().get(coverViewAtom) === view) setProblem(text)
      else showToast({ text })
    } finally {
      setBusy(false)
    }
  }
  return (
    <Dialog key="edit" title={album.name} className="cover-view" onCancel={close} onConfirm={() => void save()} confirm="Save cover" confirmDisabled={busy} aside={saveTo(to, setTo, view.folder)}>
      {whole}
      <CoverPicker artwork={album.artworks} change={change} set={pick} take={take} problem={problem} over={over} />
    </Dialog>
  )
}
