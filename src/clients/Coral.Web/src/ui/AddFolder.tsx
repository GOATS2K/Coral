import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { api, get, type Schemas } from '../api/client'
import { foldersAdded } from '../api/queries'
import { lastPart, useAddMusic, type AddMusic, type Names, type PickedFolder } from '../lib/addMusic'
import { plural } from '../lib/format'
import { Dialog } from './Dialog'
import * as I from './icons'

/** "Your folders": the path and the count, or why Coral can't add the folder. */
function YourFolders({ picked, onRemove }: { picked: PickedFolder[]; onRemove: (path: string) => void }) {
  return (
    <ul className="af-added" aria-label="Your folders" aria-live="polite">
      {picked.map((f) => (
        <li key={f.path} className={f.error ? 'bad' : undefined}>
          <I.Folder size={18} />
          {f.error ? <span className="what"><span className="ell">{f.path}</span><span className="af-error">{f.error}</span></span> : (
            <>
              <span className="ell">{f.path}</span>
              <span className="num">{f.counted ? plural(f.tracks, 'track') : `Counting · ${f.tracks.toLocaleString('en-GB')}`}</span>
            </>
          )}
          <button type="button" className="ib dim" aria-label={`Remove ${f.path}`} onClick={() => onRemove(f.path)}><I.Close size={16} /></button>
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
        {([['FolderName', 'Use the folder’s name', 'Such as “Downloads”'], ['UnknownAlbum', 'Unknown Album', 'One for each artist']] as const).map(([v, label, rel]) => (
          <label key={v} className={`dlg-choice${value === v ? ' on' : ''}`}>
            <input type="radio" name="names" data-no-focus="" checked={value === v} onChange={() => set(v)} />
            <span className="ell">{label}</span><span className="rel ell">{rel}</span>
          </label>
        ))}
      </div>
    </>
  )
}

function Content({ m }: { m: AddMusic }) {
  const { picking, up, dirs } = m
  // Another folder's list starts at its top.
  const browse = useRef<HTMLDivElement>(null)
  useEffect(() => { browse.current?.scrollTo(0, 0) }, [dirs])
  // Enter adds the folder. With an empty field it is Done, but never for an Enter held down since the add.
  const enter = (e: KeyboardEvent) => {
    if (e.key !== 'Enter' || (!m.path.trim() && !e.repeat)) return
    e.preventDefault()
    if (!e.repeat) m.add()
  }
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
          onKeyDown={enter} />
        <button type="button" className={`pill text${picking ? ' accent' : ''}`} disabled={!picking} onClick={m.add}>{m.known ?? 'Add'}</button>
      </div>
      <div ref={browse} className="af-browse" role="listbox" aria-label="Folders">
        {up !== null && <button type="button" className="af-dir up" onClick={() => m.go(up)}><I.Back size={18} />Up one folder</button>}
        {dirs?.map((d) => <button key={d} type="button" role="option" aria-selected={false} className="af-dir" onClick={() => m.go(d)}><I.Folder size={18} /><span className="ell">{lastPart(d)}</span></button>)}
        {dirs?.length === 0 && <p className="af-none">No folders in here.</p>}
        {m.dirsError && <p className="af-none" role="status">{m.dirsError}</p>}
      </div>
      {picking && <NameChoice value={m.names} set={m.setNames} />}
    </>
  )
}

const ignore = () => undefined

/** Adding music, as a dialog. Done adds the picked folders, all at once; Cancel adds none. */
export function AddFolder({ onClose }: { onClose: () => void }) {
  const m = useAddMusic(onClose)
  return (
    <Dialog title="Add your music" className={`add-folder${m.picking ? ' picked' : ''}`} onCancel={m.busy ? ignore : onClose}
      confirm="Done" confirmDisabled={!m.picked.length} busy={m.busy} onConfirm={() => void m.done()}>
      <Content m={m} />
      {m.message && <p className="dlg-note error" role="alert">{m.message}</p>}
    </Dialog>
  )
}

/** The first setup's step 2: the same wizard on the setup page. */
export function SetupMusic({ m, onLater }: { m: AddMusic; onLater: () => void }) {
  return (
    <form className={`add-folder setup${m.picking ? ' picked' : ''}`} onSubmit={(e) => { e.preventDefault(); void m.done() }}>
      <Content m={m} />
      {m.message && <p className="auth-error" role="alert">{m.message}</p>}
      <button className={`auth-button${m.picking ? ' quiet' : ''}`} disabled={!m.picked.length || m.busy}>Done</button>
      <button type="button" className="auth-other" disabled={m.busy} onClick={onLater}>Add music later</button>
    </form>
  )
}

/** A folder that is in Coral: the choice for its albums without a name, opened by a click on its row. */
export function FolderOptions({ folder, onClose }: { folder: Schemas['MusicFolderDto']; onClose: () => void }) {
  const [names, setNames] = useState(folder.albumsWithoutName)
  const [error, setError] = useState<string>()
  const [busy, setBusy] = useState(false)
  const save = async () => {
    setBusy(true)
    setError(undefined)
    try {
      foldersAdded([await get(api.PATCH('/api/music-folders/{id}', { params: { path: { id: folder.id } }, body: { albumsWithoutName: names } }))])
      onClose()
    } catch (e) {
      setError(e instanceof Error ? e.message : String(e))
      setBusy(false)
    }
  }
  return (
    <Dialog title="Music folder" className="add-folder" onCancel={busy ? ignore : onClose} confirm="Save" busy={busy}
      confirmDisabled={names === folder.albumsWithoutName} onConfirm={() => void save()}>
      <p className="af-path"><I.Folder size={18} /><span className="ell">{folder.path}</span></p>
      <NameChoice value={names} set={setNames} />
      {error && <p className="dlg-note error" role="alert">{error}</p>}
    </Dialog>
  )
}
