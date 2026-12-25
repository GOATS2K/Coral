import { atom, getDefaultStore, useAtom, useAtomValue } from 'jotai'
import { useEffect, useRef, useState } from 'react'
import type { Artwork } from '../api/client'
import { userAtom } from '../state/atoms'
import { showToast } from '../state/toast'
import { notSaved, saveCover, savedToast, type SaveTo } from '../lib/tagEditing'
import { showNotSaved } from '../state/tagEditor'
import { Cover } from './Cover'
import { Dialog } from './Dialog'
import * as I from './icons'

/** A cover picked but not saved yet. null: the cover is to be removed. */
export interface NewCover { url: string; name: string; width: number; height: number; bytes: number }
export type CoverChange = NewCover | null | undefined

/** Reads a dropped, pasted or picked file. Anything that isn't a picture says so and changes nothing. */
async function readCover(file: File | undefined): Promise<NewCover | undefined> {
  if (!file) return undefined
  const url = URL.createObjectURL(file)
  const img = new Image()
  img.src = url
  try {
    await img.decode()
    return { url, name: file.name, width: img.naturalWidth, height: img.naturalHeight, bytes: file.size }
  } catch {
    URL.revokeObjectURL(url)
    showToast({ text: 'This file is not a picture.' })
    return undefined
  }
}

const imageOf = (d: DataTransfer | null): File | undefined => {
  const files: File[] = Array.from(d?.files ?? [])
  return files.find((f) => f.type.startsWith('image/')) ?? files[0]
}

/** While a dialog with a cover is open: a picture dropped anywhere in the window, or pasted, is the new cover. */
export function useCoverDrop(take: (c: NewCover) => void) {
  const [over, setOver] = useState(false)
  const latest = useRef(take)
  useEffect(() => { latest.current = take })
  useEffect(() => {
    let depth = 0
    const files = (e: DragEvent) => !!e.dataTransfer?.types.includes('Files')
    const enter = (e: DragEvent) => { if (files(e)) { depth++; setOver(true) } }
    const leave = (e: DragEvent) => { if (files(e) && --depth <= 0) { depth = 0; setOver(false) } }
    const move = (e: DragEvent) => { if (files(e)) { e.preventDefault(); e.dataTransfer!.dropEffect = 'copy' } }
    const accept = (file: File | undefined) => void readCover(file).then((c) => { if (c) latest.current(c) })
    const drop = (e: DragEvent) => { if (!files(e)) return; e.preventDefault(); depth = 0; setOver(false); accept(imageOf(e.dataTransfer)) }
    const paste = (e: ClipboardEvent) => { const f = imageOf(e.clipboardData); if (f) { e.preventDefault(); accept(f) } }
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
export function CoverPicker({ artwork, change, set, over, edit = true }: {
  artwork?: Artwork | null; change: CoverChange; set: (c: CoverChange) => void; over: boolean; edit?: boolean
}) {
  const input = useRef<HTMLInputElement>(null)
  const has = change === undefined ? !!artwork : change !== null
  const art = change ? <img src={change.url} alt="New cover" className="cv-art" /> : <Cover artwork={change === null ? null : artwork} alt="Cover" size="original" className="cv-art" />
  if (!edit) return <div className="cv">{art}</div>
  return (
    <div className="cv">
      <button type="button" className={`cv-frame${over ? ' over' : ''}`} aria-label={has ? 'Replace the cover' : 'Add a cover'} onClick={() => input.current?.click()}>
        {art}
        <span className="cv-hint"><I.Pencil size={20} />{over ? 'Drop it here' : has ? 'Replace' : 'Add cover'}</span>
      </button>
      <input ref={input} type="file" accept="image/*" hidden data-no-focus="" onChange={(e) => { void readCover(e.target.files?.[0]).then((c) => c && set(c)); e.target.value = '' }} />
      <div className="cv-under">
        {change === undefined ? (
          <>
            <button type="button" className="pill small" onClick={() => input.current?.click()}>{has ? 'Replace' : 'Add cover'}</button>
            {has && <button type="button" className="pill small" onClick={() => set(null)}>Remove</button>}
          </>
        ) : (
          <>
            <span className="cv-new num ell">{change ? `${change.width} × ${change.height} · ${size(change.bytes)}` : 'The cover will be removed.'}</span>
            <button type="button" className="pill small" onClick={() => set(undefined)}>Undo</button>
          </>
        )}
      </div>
    </div>
  )
}

/**
 * Just the cover of an album: opened by a click on it, or by dropping a picture on it. Admins can replace it; the
 * album's tracks get it (folderOffered: the album is alone in its folder, so Folder is offered).
 */
export interface CoverView { title: string; artwork?: Artwork | null; dropped?: File; trackIds: string[]; folderOffered?: boolean }
export const coverViewAtom = atom<CoverView | null>(null)
export function openCover(v: CoverView) { getDefaultStore().set(coverViewAtom, v) }

export function CoverDialog({ saveTo, saveToValue }: { saveTo: (folder: boolean) => React.ReactNode; saveToValue: SaveTo }) {
  const [view, setView] = useAtom(coverViewAtom)
  return view ? <Open key={view.title} view={view} saveTo={saveTo(!!view.folderOffered)} to={saveToValue} close={() => setView(null)} /> : null
}

function Open({ view, saveTo, to, close }: { view: CoverView; saveTo: React.ReactNode; to: SaveTo; close: () => void }) {
  const admin = useAtomValue(userAtom)?.role === 'Admin'
  const [change, set] = useState<CoverChange>()
  const [busy, setBusy] = useState(false)
  const over = useCoverDrop((c) => admin && set(c))
  useEffect(() => { void readCover(view.dropped).then((c) => c && set(c)) }, [view.dropped])
  if (change === undefined) {
    return (
      <Dialog title={view.title} className="cover-view" onClose={close} onCancel={close}>
        <CoverPicker artwork={view.artwork} change={change} set={set} over={admin && over} edit={admin} />
      </Dialog>
    )
  }
  const target = to === 'folder' && !view.folderOffered ? 'files' : to
  const save = async () => {
    setBusy(true)
    try {
      const picture = change ? await (await fetch(change.url)).blob() : null
      const result = await saveCover(view.trackIds, picture, target)
      savedToast(result, 'cover')
      const failed = notSaved(result)
      if (failed.length) {
        showNotSaved({ results: failed, saved: result.saved, saveInCoral: async () => savedToast(await saveCover(view.trackIds, picture, 'coral'), 'cover') })
      }
      close()
    } catch (e) {
      showToast({ text: e instanceof Error ? e.message : 'Coral could not save the cover.' })
    } finally {
      setBusy(false)
    }
  }
  return (
    <Dialog key="edit" title={view.title} className="cover-view" onCancel={close} onConfirm={() => void save()} confirm="Save cover" confirmDisabled={busy} aside={saveTo}>
      <CoverPicker artwork={view.artwork} change={change} set={set} over={over} />
    </Dialog>
  )
}
