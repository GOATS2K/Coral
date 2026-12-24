import { plural } from '../lib/format'
import { Dialog } from './Dialog'
import * as I from './icons'

/** What albums without a name are called: the folder's name, or Unknown Album. */
export type Names = 'folder' | 'unknown'

/** A folder picked in the wizard. Coral only counts its tracks; nothing is added before Done. */
export interface PickedFolder { path: string; names: Names; tracks: number; counted: boolean; error?: string }

const n = (v: number) => v.toLocaleString('en-GB')
const last = (p: string) => p.split(/[\\/]/).filter(Boolean).at(-1) ?? p

/** "Your folders": the path and the count, or why Coral can't add the folder. */
function YourFolders({ picked, onRemove }: { picked: PickedFolder[]; onRemove: (f: PickedFolder) => void }) {
  return (
    <ul className="af-added" aria-label="Your folders" aria-live="polite">
      {picked.map((f) => (
        <li key={f.path} className={f.error ? 'bad' : undefined}>
          <I.Folder size={18} />
          {f.error ? <span className="what"><span className="ell">{f.path}</span><span className="af-error">{f.error}</span></span> : (
            <>
              <span className="ell">{f.path}</span>
              <span className="num">{f.counted ? plural(f.tracks, 'track') : `Counting · ${n(f.tracks)}`}</span>
            </>
          )}
          <button type="button" className="ib dim" aria-label={`Remove ${f.path}`} onClick={() => onRemove(f)}><I.Close size={16} /></button>
        </li>
      ))}
    </ul>
  )
}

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

/** What the wizard shows and does. Its state comes from the server's folder list, count and batch call. */
export interface AddMusic {
  path: string; setPath: (p: string) => void
  names: Names; setNames: (v: Names) => void
  picked: PickedFolder[]; add: () => void; remove: (f: PickedFolder) => void
  /** The folders in the field's folder, and the one above it (null at the top). */
  dirs: string[] | undefined; up: string | null
  /** The field's folder is on the list ("Added") or in Coral ("In Coral"). */
  known: 'Added' | 'In Coral' | null
}

function Content({ m }: { m: AddMusic }) {
  const at = m.path.trim()
  const picking = !!at && !m.known
  const up = m.up
  return (
    <>
      {m.picked.length > 0 && (
        <>
          <p className="dlg-label">Your folders</p>
          <YourFolders picked={m.picked} onRemove={m.remove} />
          <p className="dlg-label">Add another folder</p>
        </>
      )}
      <div className="af-path-row">
        <input className="field" aria-label="Folder" placeholder="Choose a folder, or type its path" value={m.path} spellCheck={false} onChange={(e) => m.setPath(e.target.value)}
          onKeyDown={(e) => { if (e.key === 'Enter' && at) { e.preventDefault(); if (picking) m.add() } }} />
        <button type="button" className={`pill text${picking ? ' accent' : ''}`} disabled={!picking} onClick={m.add}>{m.known ?? 'Add'}</button>
      </div>
      <div className="af-browse" role="listbox" aria-label="Folders">
        {up !== null && <button type="button" className="af-dir up" onClick={() => m.setPath(up)}><I.Back size={18} />Up one folder</button>}
        {m.dirs?.map((d) => <button key={d} type="button" role="option" aria-selected={false} className="af-dir" onClick={() => m.setPath(d)}><I.Folder size={18} /><span className="ell">{last(d)}</span></button>)}
        {m.dirs?.length === 0 && <p className="af-none">No folders in here.</p>}
      </div>
      {picking && <NameChoice value={m.names} set={m.setNames} />}
    </>
  )
}

/** Adding music, as a dialog. Done adds the picked folders, all at once; Cancel adds none. */
export function AddFolder({ m, onDone, onClose }: { m: AddMusic; onDone: () => void; onClose: () => void }) {
  const picking = !!m.path.trim() && !m.known
  return (
    <Dialog title="Add your music" className={`add-folder${picking ? ' picked' : ''}`} onCancel={onClose} confirm="Done" confirmDisabled={!m.picked.length} onConfirm={onDone}>
      <Content m={m} />
    </Dialog>
  )
}
