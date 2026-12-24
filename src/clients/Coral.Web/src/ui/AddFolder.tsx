import { atom, getDefaultStore, useAtomValue } from 'jotai'
import { useEffect, useState } from 'react'
import { plural } from '../lib/format'
import { Dialog } from './Dialog'
import * as I from './icons'

/**
 * DESIGN ONLY: adding a music folder. One dialog: pick the folder on the server, say what albums without a name are
 * called, Add. Then it stays and shows the scan until it is done; closing it never stops the scan.
 */
const n = (v: number) => v.toLocaleString('en-GB')
const last = (p: string) => p.split(/[\\/]/).filter(Boolean).at(-1) ?? p
const parent = (p: string) => p.replace(/[\\/][^\\/]*$/, '').replace(/^([A-Z]:)$/, '$1')

function Browse({ path, setPath }: { path: string; setPath: (p: string) => void }) {
  const [dirs, setDirs] = useState<string[]>()
  useEffect(() => {
    let live = true
    void fetch(`/api/design/dirs?path=${encodeURIComponent(path)}`).then((r) => r.json() as Promise<string[]>).then((d) => { if (live) setDirs(d) })
    return () => { live = false }
  }, [path])
  return (
    <div className="af-browse" role="listbox" aria-label="Folders">
      {path && <button type="button" className="af-dir up" onClick={() => setPath(/^[A-Z]:$/.test(path) || !/[\\/]/.test(path) ? '' : parent(path))}><I.Back size={18} />Up one folder</button>}
      {dirs?.map((d) => <button key={d} type="button" role="option" aria-selected={false} className="af-dir" onClick={() => setPath(d)}><I.Folder size={18} /><span className="ell">{last(d)}</span></button>)}
      {dirs && !dirs.length && <p className="af-none">No folders in here.</p>}
    </div>
  )
}

export type Names = 'folder' | 'unknown'
export interface DesignFolder { path: string; names: Names; found: number; done: number; total: number }
export const designFoldersAtom = atom<DesignFolder[]>([])
const store = getDefaultStore()
const isDone = (f: DesignFolder) => f.total > 0 && f.done >= f.total
// The made-up scan runs outside the dialog: closing it never stops it. Files are found first, then read.
setInterval(() => {
  const list = store.get(designFoldersAtom)
  if (list.some((f) => !isDone(f))) store.set(designFoldersAtom, list.map((f) => isDone(f) ? f : f.total ? { ...f, done: Math.min(f.total, f.done + 137) } : f.found > 8000 ? { ...f, total: f.found } : { ...f, found: f.found + 241 }))
}, 90)

/** What a folder's row says, as today's rows do. */
export const designStatus = (f: DesignFolder) => isDone(f) ? plural(f.total, 'track') : f.total ? `Scanning · ${n(f.done)} of ${n(f.total)}` : `Scanning · ${n(f.found)} files found`

function NameChoice({ value, set }: { value: Names; set: (v: Names) => void }) {
  return (
    <>
      <p className="dlg-label" id="af-names">Albums without a name</p>
      <div role="radiogroup" aria-labelledby="af-names" className="dlg-choices">
        {([['folder', 'Use the folder’s name', 'Such as “Downloads”'], ['unknown', 'Unknown Album', 'One for each artist']] as const).map(([v, label, rel]) => (
          <label key={v} className={`dlg-choice${value === v ? ' on' : ''}`}>
            <input type="radio" name="names" data-no-focus="" checked={value === v} onChange={() => set(v)} />
            <span className="ell">{label}</span><span className="rel ell">{rel}</span>
          </label>
        ))}
      </div>
    </>
  )
}

/** A folder that is in Coral already: the same choice, opened by a click on its row. */
export function FolderOptions({ folder, onClose }: { folder: DesignFolder; onClose: () => void }) {
  const [names, setNames] = useState(folder.names)
  const save = () => { store.set(designFoldersAtom, store.get(designFoldersAtom).map((f) => f.path === folder.path ? { ...f, names } : f)); onClose() }
  return (
    <Dialog title="Music folder" className="add-folder" onCancel={onClose} confirm="Save" confirmDisabled={names === folder.names} onConfirm={save}>
      <p className="af-path ell"><I.Folder size={18} />{folder.path}</p>
      <NameChoice value={names} set={setNames} />
    </Dialog>
  )
}

/** A folder picked in the dialog. Coral only counts its songs; nothing is added before Done. */
interface Picked { path: string; names: Names; songs: number; counted: boolean }
const same = (a: string, b: string) => a.toLowerCase() === b.toLowerCase()

/** The wizard's state and content, the same in the dialog and in the first setup. */
function useWizard() {
  const [path, setPath] = useState('')
  const [names, setNames] = useState<Names>('folder')
  const [picked, setPicked] = useState<Picked[]>([])
  const inCoral = useAtomValue(designFoldersAtom)
  const counting = picked.some((f) => !f.counted)
  // A made-up count: another total for each folder.
  useEffect(() => {
    if (!counting) return
    const t = setTimeout(() => setPicked((l) => l.map((f) => f.counted ? f : { ...f, songs: f.songs + 211, counted: f.songs + 211 > 900 + (f.path.length * 1373) % 8000 })), 80)
    return () => clearTimeout(t)
  }, [counting, picked])
  const at = path.trim()
  const known = inCoral.some((f) => same(f.path, at)) ? 'In Coral' : picked.some((f) => same(f.path, at)) ? 'Added' : null
  const add = () => { setPicked([...picked, { path: at, names, songs: 0, counted: false }]); setPath(''); setNames('folder') }
  const save = () => store.set(designFoldersAtom, [...inCoral, ...picked.map((f) => ({ path: f.path, names: f.names, found: f.songs, done: 0, total: f.counted ? f.songs : 0 }))])
  const content = (
    <>
      {picked.length > 0 && (
        <>
          <p className="dlg-label">Your folders</p>
          <ul className="af-added" aria-label="Your folders" aria-live="polite">
            {picked.map((f) => (
              <li key={f.path}>
                <I.Folder size={18} /><span className="ell">{f.path}</span><span className="num">{f.counted ? plural(f.songs, 'track') : `Counting · ${n(f.songs)}`}</span>
                <button type="button" className="ib dim" aria-label={`Remove ${f.path}`} onClick={() => setPicked(picked.filter((x) => x !== f))}><I.Close size={16} /></button>
              </li>
            ))}
          </ul>
          <p className="dlg-label">Add another folder</p>
        </>
      )}
      <div className="af-path-row">
        <input className="field" aria-label="Folder" placeholder="Choose a folder, or type its path" value={path} spellCheck={false} onChange={(e) => setPath(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter' && at) { e.preventDefault(); if (!known) add() } }} />
        <button type="button" className={`pill text${at && !known ? ' accent' : ''}`} disabled={!at || !!known} onClick={add}>{known ?? 'Add'}</button>
      </div>
      <Browse key={path} path={path} setPath={setPath} />
      {at && !known && <NameChoice value={names} set={setNames} />}
    </>
  )
  return { content, save, ready: picked.length > 0, picking: !!at && !known }
}

/** Settings › Music folders. Done adds the picked folders, all at once; Cancel adds none. */
export function AddFolder({ onClose }: { onClose: () => void }) {
  const w = useWizard()
  return (
    <Dialog title="Add your music" className={`add-folder${w.picking ? ' picked' : ''}`} onCancel={onClose} confirm="Done" confirmDisabled={!w.ready} onConfirm={() => { w.save(); onClose() }}>
      {w.content}
    </Dialog>
  )
}

/** The first setup's step 2: the same wizard on the setup page. Done opens Home, where the scan shows. */
export function SetupMusic({ onDone }: { onDone: () => void }) {
  const w = useWizard()
  return (
    <div className={`add-folder setup${w.picking ? ' picked' : ''}`}>
      {w.content}
      <button type="button" className={`auth-button${w.picking ? ' quiet' : ''}`} disabled={!w.ready} onClick={() => { w.save(); onDone() }}>Done</button>
      <button type="button" className="auth-other" onClick={onDone}>Add music later</button>
    </div>
  )
}
