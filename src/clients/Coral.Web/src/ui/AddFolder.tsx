import { useQuery } from '@tanstack/react-query'
import { useEffect, useRef, useState, type KeyboardEvent } from 'react'
import { api, get, type Schemas } from '../api/client'
import { foldersAdded, foldersChanged, keys } from '../api/queries'
import { lastPart, splitPath, useAddMusic, type AddMusic, type Names, type PickedFolder } from '../lib/addMusic'
import { plural } from '../lib/format'
import { Dialog } from './Dialog'
import * as I from './icons'

/**
 * A folder's path. When it is too long its start is cut, and a long name of the folder itself wraps: it can always be
 * read. The whole path is the tooltip, and what screen readers say.
 */
export function FolderPath({ path, id }: { path: string; id?: string }) {
  const [above, name] = splitPath(path)
  return (
    <span className="folder-path" title={path}>
      <span className="sr-only" id={id}>{path}</span>
      {above && <span className="above" aria-hidden="true"><bdi dir="ltr">{above}</bdi></span>}
      <span className="name" aria-hidden="true">{name}</span>
    </span>
  )
}

/** "Your folders": the path and the count, or why Coral can't add the folder. */
function YourFolders({ picked, refused, onRemove, onCombine }: {
  picked: PickedFolder[]; refused: number; onRemove: (path: string) => void; onCombine: (path: string) => void
}) {
  // Done came back with problems: the first one gets the focus, in view (the list may be longer than its box). Screen
  // readers say the focused row, so the list itself is no live region.
  const list = useRef<HTMLUListElement>(null)
  useEffect(() => {
    if (!refused) return
    const first = list.current?.querySelector<HTMLLIElement>('.bad')
    first?.focus({ preventScroll: true })
    first?.scrollIntoView({ block: 'nearest' })
  }, [refused])
  return (
    <ul ref={list} className="af-added" aria-label="Your folders">
      {picked.map((f, i) => (
        <li key={f.path} className={f.combineWith ? 'noted' : undefined} {...(f.error && { className: 'bad', tabIndex: -1, 'aria-labelledby': `af-path-${i} af-error-${i}` })}>
          <I.Folder size={18} />
          {f.error ? <span className="what"><FolderPath path={f.path} id={`af-path-${i}`} /><span className="af-error" id={`af-error-${i}`}>{f.error}</span>
            {f.canCombine && <button type="button" className="pill text small" onClick={(e) => {
              onCombine(f.path)
              // Done is next, in the dialog and on the setup page
              e.currentTarget.form?.querySelector<HTMLButtonElement>('button:not([type=button])')?.focus()
            }}>Combine</button>}</span> : (
            <>
              {f.combineWith ? (
                <span className="what"><FolderPath path={f.path} />
                  <span className="af-note">Coral combines it with {f.combineWith.length === 1 ? lastPart(f.combineWith[0]) : `${f.combineWith.length} folders`}. Plays, favourites and playlists stay.</span></span>
              ) : <FolderPath path={f.path} />}
              <span className="num">{f.counted ? plural(f.tracks, 'track') : `Counting · ${f.tracks.toLocaleString('en-GB')}`}</span>
            </>
          )}
          <button type="button" className="ib dim" aria-label={`Remove ${f.path}`} onClick={() => onRemove(f.path)}><I.Close size={16} /></button>
        </li>
      ))}
    </ul>
  )
}

function NameChoice({ value, set, onKeyDown }: { value: Names; set: (v: Names) => void; onKeyDown?: (e: KeyboardEvent) => void }) {
  return (
    <>
      <p className="dlg-label" id="af-names">Albums without a name</p>
      <div role="radiogroup" aria-labelledby="af-names" className="dlg-choices" onKeyDown={onKeyDown}>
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
  // Enter adds the folder, in the field and on the choice for its albums. With an empty field it is Done, but never for an Enter held down since the add.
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
          <YourFolders picked={m.picked} refused={m.refused} onRemove={m.remove} onCombine={m.combine} />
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
        {dirs?.map((d) => <button key={d} type="button" role="option" aria-selected={false} title={lastPart(d)} className="af-dir" onClick={() => m.go(d)}><I.Folder size={18} /><span className="ell">{lastPart(d)}</span></button>)}
        {dirs?.length === 0 && <p className="af-none">No folders in here.</p>}
        {m.dirsError && <p className="af-none" role="status">{m.dirsError}</p>}
      </div>
      {picking && <NameChoice value={m.names} set={m.setNames} onKeyDown={enter} />}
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
export function FolderOptions({ folder, onClose, onRemove }: { folder: Schemas['MusicFolderDto']; onClose: () => void; onRemove: () => void }) {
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
      confirmDisabled={names === folder.albumsWithoutName} onConfirm={() => void save()}
      aside={<button type="button" className="dlg-remove" disabled={busy} onClick={onRemove}>Remove folder</button>}>
      <p className="af-path"><I.Folder size={18} /><FolderPath path={folder.path} /></p>
      <NameChoice value={names} set={setNames} />
      {error && <p className="dlg-note error" role="alert">{error}</p>}
    </Dialog>
  )
}

/** Asks before a folder leaves Coral, with what goes. Remove is off until Coral has counted. */
export function RemoveFolder({ folder, onClose, onCancel }: { folder: Schemas['MusicFolderDto']; onClose: () => void; onCancel: () => void }) {
  const params = { params: { path: { id: folder.id } } }
  const count = useQuery({ queryKey: keys.folderRemoval(folder.id), queryFn: () => get(api.GET('/api/music-folders/{id}/removal', params)), staleTime: 0, gcTime: 0 })
  const [failed, setFailed] = useState<unknown>()
  const [busy, setBusy] = useState(false)
  const removal = count.data
  const problem = failed ?? count.error
  const remove = async () => {
    setBusy(true)
    setFailed(undefined)
    try {
      await get(api.DELETE('/api/music-folders/{id}', params))
      await foldersChanged()
      onClose()
    } catch (e) {
      setFailed(e)
      setBusy(false)
    }
  }
  return (
    <Dialog title="Remove this folder?" className="remove-folder" destructive confirm="Remove" confirmDisabled={!removal} busy={busy}
      onConfirm={() => void remove()} onCancel={busy ? ignore : onCancel}>
      <p className="af-path"><I.Folder size={18} /><FolderPath path={folder.path} /></p>
      <p className="dlg-body">
        {!!removal?.tracks && `${plural(removal.tracks, 'track')}${removal.albums ? ` and ${plural(removal.albums, 'album')}` : ''} ${removal.tracks + removal.albums === 1 ? 'leaves' : 'leave'} Coral. In playlists ${removal.tracks === 1 ? 'the track stays' : 'the tracks stay'}, greyed out. `}
        The files stay on the disk.
      </p>
      {!!removal?.tracks && <p className="dlg-body">Everything comes back when you add the folder again.</p>}
      {problem != null && <p className="dlg-note error" role="alert">{problem instanceof Error ? problem.message : 'Something went wrong.'}</p>}
    </Dialog>
  )
}
