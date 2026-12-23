import { useAtom } from 'jotai'
import { Fragment, useState } from 'react'
import { plural } from '../lib/format'
import { Cover } from './Cover'
import { Dialog } from './Dialog'
import * as I from './icons'
import { tagEditorAtom, type TagEditorRequest, type TagTab } from '../state/tagEditor'
import { artistCredits, baseName, type Piece, creditLine, folderOf, formatPattern, patterns, readPattern, titleCredits, type TagFile } from './tagPattern'

/*
 * DESIGN ONLY (task 463): the tag editor's screens, drawn from files given to openTagEditor (real files of the test
 * library). Nothing is read from or written to the server yet. Two options: 'dialog' (one dialog with four tabs) and
 * 'page' (the files and their tags side by side; Rename, From names and Cover open as dialogs).
 */

/** Coral's own fields, in this order and with these names. Any other tag shows its own name. */
const known: [string, string][] = [
  ['title', 'Title'], ['artist', 'Artist'], ['album', 'Album'], ['album_artist', 'Album artist'], ['date', 'Year'],
  ['track', 'Track'], ['disc', 'Disc'], ['genre', 'Genre'], ['label', 'Label'], ['comment', 'Comment'],
]
const tagName = (key: string) => known.find(([k]) => k === key)?.[1] ?? key.toUpperCase()

/** Tags other apps keep for themselves: DJ software's markers, or values that aren't text. */
const appDataPrefixes = ['serato_', 'traktor', 'rekordbox', 'engine_']
const isAppData = (key: string, files: TagFile[]) =>
  appDataPrefixes.some((p) => key.toLowerCase().startsWith(p))
  // eslint-disable-next-line no-control-regex
  || files.some((f) => /[\u0000-\u0008\u000e-\u001f]/.test(f.tags[key] ?? ''))

/** Long text (lyrics, a long comment) gets a field of several lines. */
const isLong = (v: string | null) => !!v && (v.length > 80 || v.includes('\n'))

/** The tags of the files: one row per name, with the value they share, or null when they differ. */
function rows(files: TagFile[]) {
  // Coral's own fields always show, also when empty; then every other tag the files have, long text (lyrics) too.
  // Only app data (Serato's markers and the like, or binary values) is kept as it is and not shown.
  const keys = [...new Set([...known.map(([k]) => k), ...files.flatMap((f) => Object.keys(f.tags))])].filter((k) => known.some(([x]) => x === k) || !isAppData(k, files))
  const order = (k: string) => { const i = known.findIndex(([x]) => x === k); return i < 0 ? known.length : i }
  keys.sort((a, b) => order(a) - order(b) || a.localeCompare(b))
  return keys.map((key) => {
    const values = new Set(files.map((f) => f.tags[key] ?? ''))
    return { key, value: values.size === 1 ? [...values][0] : null }
  })
}

function TagList({ r, files }: { r: TagEditorRequest; files: TagFile[] }) {
  const coral = r.coralOnly ?? {}
  const [edits, setEdits] = useState<Record<string, string>>(r.edits ?? {})
  // How Coral reads the names in Title and Artist: shown only when it is the same for every file.
  const reads = (key: string) => {
    if (key !== 'title' && key !== 'artist') return null
    const parse = key === 'title' ? titleCredits : artistCredits
    const lines = new Set(files.map((f) => creditLine(parse(edits[key] ?? f.tags[key] ?? ''))))
    const line = lines.size === 1 ? [...lines][0] : ''
    return line || null
  }
  return (
    <>
      <div className="tag-list" role="list" aria-label="Tags">
        {rows(files).map(({ key, value }) => {
          const shown = edits[key] ?? value
          const line = reads(key)
          return (
            <div key={key} className="tag-row" role="listitem">
              <label className="tag-key ell" htmlFor={`tag-${key}`}>{tagName(key)}</label>
              <span className="tag-cell">
                {isLong(shown)
                  ? <textarea id={`tag-${key}`} className="field tag-value long" value={shown ?? ''} spellCheck={false}
                    onChange={(e) => setEdits({ ...edits, [key]: e.target.value })} />
                  : <input id={`tag-${key}`} className="field tag-value" value={shown ?? ''} placeholder={shown === null ? 'Different values' : ''}
                    onChange={(e) => setEdits({ ...edits, [key]: e.target.value })} aria-describedby={line ? `reads-${key}` : undefined} />}
                {line && <span className="tag-reads ell" id={`reads-${key}`}>{line}</span>}
                {coral[key] !== undefined && <span className="tag-where">Only in Coral. The file has {coral[key] ? `“${coral[key]}”` : 'none'}.</span>}
              </span>
              <button type="button" className="ib tag-remove" aria-label={`Remove ${tagName(key)}`}><I.Minus size={18} /></button>
            </div>
          )
        })}
        {r.added && (
          <div className="tag-row new" role="listitem">
            <input className="field tag-key-field" aria-label="Tag name" defaultValue={r.added.key} placeholder="Name" />
            <span className="tag-cell"><input className="field tag-value" aria-label="Value" defaultValue={r.added.value} placeholder="Value" /></span>
            <button type="button" className="ib tag-remove" aria-label="Remove tag"><I.Minus size={18} /></button>
          </div>
        )}
        <button type="button" className="tag-add"><I.Plus size={18} />Add tag</button>
      </div>
      {!!r.unwritable && <p className="dlg-note"><I.Warning size={14} /> {r.unwritable === 1 ? '1 file is read-only. Coral cannot save it.' : `${r.unwritable} files are read-only. Coral cannot save them.`}</p>}
    </>
  )
}

/** Where tag changes go. Shown left of the dialog's buttons. */
function SaveTo({ value }: { value: 'files' | 'coral' }) {
  const [v, setV] = useState(value)
  return (
    <span className="tag-saveto">
      <span id="saveto-label">Save to</span>
      <span className="segmented" role="radiogroup" aria-labelledby="saveto-label">
        <button type="button" role="radio" aria-checked={v === 'files'} aria-pressed={v === 'files'} onClick={() => setV('files')}>Files</button>
        <button type="button" role="radio" aria-checked={v === 'coral'} aria-pressed={v === 'coral'} onClick={() => setV('coral')}>Only Coral</button>
      </span>
    </span>
  )
}

/** The pattern field with its patterns menu (recent and ready-made) and a live example from the first file. */
function PatternField({ kind, value, onChange, open, example }: {
  kind: 'rename' | 'names'; value: string; onChange: (v: string) => void; open?: boolean; example: React.ReactNode
}) {
  const [menu, setMenu] = useState(!!open)
  const list = patterns[kind]
  const pick = (p: string) => { onChange(p); setMenu(false) }
  return (
    <div className="tag-pattern-wrap">
      <div className="tag-pattern">
        <textarea className="field tag-pattern-field" aria-label="Template" value={value} onChange={(e) => onChange(e.target.value)} spellCheck={false} />
        <button type="button" className="pill small" aria-haspopup="menu" aria-expanded={menu} onClick={() => setMenu(!menu)}>Templates<I.ChevronDown size={16} /></button>
      </div>
      {menu && (
        <div className="ctx-menu tag-patterns" role="menu" aria-label="Templates">
          <div className="hdr">Recent</div>
          {list.recent.map((p) => <button key={p} type="button" role="menuitem" onClick={() => pick(p)}><span className="label">{p}</span></button>)}
          <div className="sep" />
          <div className="hdr">Ready-made</div>
          {list.ready.map(([label, p]) => (
            <button key={p} type="button" role="menuitem" onClick={() => pick(p)} className="two">
              <span className="label">{label}</span><span className="tag-p ell">{p}</span>
            </button>
          ))}
        </div>
      )}
      <div className="tag-example">{example}</div>
    </div>
  )
}

/** Draws a new name: replaced characters and empty tags marked. */
function Pieces({ pieces }: { pieces: Piece[] }) {
  return <>{pieces.map((p, i) => p.kind === 'empty' ? <span key={i} className="tag-mark empty" title={`${p.tag} is empty`}>∅</span>
    : p.kind === 'replaced' ? <span key={i} className="tag-mark">{p.text}</span> : <Fragment key={i}>{p.text}</Fragment>)}</>
}

/** A result's folder and file name, split at the pattern's last "/". */
function splitPath(pieces: Piece[]) {
  const at = pieces.findLastIndex((p) => !p.kind && p.text.includes('/'))
  if (at < 0) return { folder: [] as Piece[], file: pieces }
  const cut = pieces[at].text.lastIndexOf('/')
  return {
    folder: [...pieces.slice(0, at), { text: pieces[at].text.slice(0, cut) }],
    file: [{ text: pieces[at].text.slice(cut + 1) }, ...pieces.slice(at + 1)],
  }
}

/** File names from tags: every new name, and its folder, before anything changes. */
function RenamePane({ r, files }: { r: TagEditorRequest; files: TagFile[] }) {
  const [pattern, setPattern] = useState(r.pattern ?? patterns.rename.recent[0])
  const results = files.map((f) => {
    const out = formatPattern(pattern, f)
    const ext = baseName(f.path).slice(baseName(f.path).lastIndexOf('.'))
    const parts = splitPath(out.pieces)
    const folder = parts.folder.map((p) => p.text).join('')
    return { f, out, ext, parts, folder }
  })
  const error = results.find((x) => x.out.error)?.out.error
  const first = results[0]
  const moves = results.filter((x) => x.folder && x.folder !== folderOf(x.f.path)).length
  const empties = [...new Set(results.flatMap((x) => x.out.empty))]
  const replaced = results.some((x) => x.out.replaced)
  return (
    <>
      <PatternField kind="rename" value={pattern} onChange={setPattern} open={r.patternsOpen}
        example={error ? <span className="error">{error}</span> : first && (
          <>
            <span className="tag-example-label">Example</span>
            {first.folder && <span className="tag-example-line"><I.Folder size={14} /><span><Pieces pieces={first.parts.folder} /></span></span>}
            <span className="tag-example-line"><I.Note size={14} /><span><Pieces pieces={first.parts.file} />{first.ext}</span></span>
          </>
        )} />
      {!error && (
        <>
          {(moves > 0 || empties.length > 0 || replaced) && (
            <ul className="tag-notes">
              {moves > 0 && <li><I.Folder size={16} />{moves === files.length ? `All files move to a new folder. The cover image moves too.` : `${plural(moves, 'file')} move to a new folder.`}</li>}
              {empties.map((t) => {
                const n = results.filter((x) => x.out.empty.includes(t)).length
                return <li key={t} className="warn"><I.Warning size={16} />{t} is empty in {plural(n, 'file')}. It is left out.</li>
              })}
              {replaced && <li className="warn"><I.Warning size={16} />Some tags have characters a file name cannot have. They become “-”.</li>}
            </ul>
          )}
          <ul className="dlg-files tag-preview" aria-label="New names">
            {results.map(({ f, parts, folder, ext }, i) => (
              <Fragment key={f.path}>
                {folder !== results[i - 1]?.folder && (
                  <li className="tag-folder"><I.Folder size={16} /><span className="ell">{folder ? <Pieces pieces={parts.folder} /> : 'Music folder'}</span></li>
                )}
                <li>
                  <span className="head"><span className="ell"><Pieces pieces={parts.file} />{ext}</span></span>
                  <span className="from ell">Now: {baseName(f.path)}</span>
                </li>
              </Fragment>
            ))}
          </ul>
        </>
      )}
      <p className="dlg-note">Other apps, such as Rekordbox, lose renamed files.</p>
    </>
  )
}

/** Tags from file names: what each file gives, before anything changes. */
function NamesPane({ r, files }: { r: TagEditorRequest; files: TagFile[] }) {
  const [pattern, setPattern] = useState(r.pattern ?? patterns.names.recent[0])
  const read = files.map((f) => ({ f, ...readPattern(pattern, f) }))
  const names = read[0]?.names ?? []
  const first = read[0]
  const misses = read.filter((x) => !x.values).length
  return (
    <>
      <PatternField kind="names" value={pattern} onChange={setPattern} open={r.patternsOpen}
        example={first && (
          <>
            <span className="tag-example-label">Example</span>
            <span className="tag-example-line"><I.Note size={14} /><span>{baseName(first.f.path)}</span></span>
            {first.values
              ? <dl className="tag-example-tags">{names.map((n, i) => <Fragment key={n}><dt>{tagName(n.toLowerCase())}</dt><dd>{first.values![i]}</dd></Fragment>)}</dl>
              : <span className="tag-example-line">It does not match.</span>}
          </>
        )} />
      {misses > 0 && <ul className="tag-notes"><li className="warn"><I.Warning size={16} />{misses === 1 ? 'Template cannot be applied to 1 file, it does not match' : `Template cannot be applied to ${misses} files, they do not match`}</li></ul>}
      <div className="tag-table-wrap">
        <table className="tag-table">
          <thead><tr>{names.map((n) => <th key={n}>{tagName(n.toLowerCase())}</th>)}</tr></thead>
          <tbody>
            {read.map(({ f, values }) => (
              <tr key={f.path}>
                {values ? values.map((v, i) => <td key={i} className="ell">{v}</td>)
                  : <td colSpan={names.length} className="miss"><span className="ell">{baseName(f.path)}</span><span className="tag-nofit">No match</span></td>}
              </tr>
            ))}
          </tbody>
        </table>
      </div>
    </>
  )
}

function CoverPane({ r }: { r: TagEditorRequest }) {
  const [where, setWhere] = useState<'files' | 'folder' | 'coral'>('files')
  const choices: [typeof where, string][] = [['files', 'Each file'], ...(r.folderCover ? [['folder', 'Album folder']] as [typeof where, string][] : []), ['coral', 'Only Coral']]
  return (
    <>
      <div className="tag-cover">
        <Cover artwork={r.artwork} alt="Cover" size="original" className="tag-cover-art" />
        <div className="tag-cover-buttons">
          {r.artwork ? <><button type="button" className="pill small">Replace</button><button type="button" className="pill small">Remove</button></>
            : <button type="button" className="pill small">Add cover</button>}
        </div>
      </div>
      <p className="dlg-label" id="cover-where">Save to</p>
      <div role="radiogroup" aria-labelledby="cover-where" className="dlg-choices tag-cover-where">
        {choices.map(([k, label]) => (
          <label key={k} className={`dlg-choice${where === k ? ' on' : ''}`}>
            <input type="radio" name="cover-where" checked={where === k} onChange={() => setWhere(k)} />
            <span className="ell">{label}</span>
          </label>
        ))}
      </div>
    </>
  )
}

const tabs: [TagTab, string][] = [['tags', 'Tags'], ['rename', 'Rename'], ['names', 'From names'], ['cover', 'Cover']]

function confirmLabel(tab: TagTab, n: number) {
  if (tab === 'rename') return `Rename ${plural(n, 'file')}`
  if (tab === 'cover') return 'Save cover'
  return 'Save'
}

function Head({ r, n }: { r: TagEditorRequest; n: number }) {
  return (
    <div className="td-head">
      <Cover artwork={r.artwork} alt="" size="small" className="td-art" />
      <span className="td-title">
        <b className="ell">{r.title}</b>
        <span className="ell">{plural(n, 'file')}</span>
      </span>
    </div>
  )
}

function Pane({ tab, r, files }: { tab: TagTab; r: TagEditorRequest; files: TagFile[] }) {
  if (tab === 'rename') return <RenamePane r={r} files={files} />
  if (tab === 'names') return <NamesPane r={r} files={files} />
  if (tab === 'cover') return <CoverPane r={r} />
  return <TagList r={r} files={files} />
}

/** The editor: one dialog, the four jobs as tabs. */
function TagDialog({ r, close }: { r: TagEditorRequest; close: () => void }) {
  const [tab, setTab] = useState<TagTab>(r.tab ?? 'tags')
  return (
    <Dialog title="Edit tags" onCancel={close} onConfirm={close} confirm={confirmLabel(tab, r.files.length)} className="tag-editor"
      aside={(tab === 'tags' || tab === 'names') && <SaveTo value={r.saveTo ?? 'files'} />}>
      <Head r={r} n={r.files.length} />
      <div className="segmented tag-tabs" role="group" aria-label="Edit">
        {tabs.map(([t, label]) => <button key={t} type="button" aria-pressed={tab === t} onClick={() => setTab(t)}>{label}</button>)}
      </div>
      <div className="tag-body"><Pane tab={tab} r={r} files={r.files} /></div>
    </Dialog>
  )
}

/**
 * After saving, when some files can't be saved (read-only, a format Coral can't write, a drive that is gone): each
 * with its reason and "Save in Coral". A file that is playing or in use asks nothing: Coral saves it by itself when it
 * is free, and its row only says so. When only such files are left, a toast replaces this dialog (savedToast).
 */
function Failed({ r, close }: { r: TagEditorRequest; close: () => void }) {
  const failed = r.failed ?? []
  const stuck = failed.filter((f) => !f.busy)
  const waiting = failed.length - stuck.length
  const saved = r.files.length - failed.length
  return (
    <Dialog title={`${plural(stuck.length, 'file')} not saved`} onCancel={close} onConfirm={close} confirm="Done" single="confirm" className="files">
      <p className="dlg-body">{plural(saved, 'file')} saved.{waiting > 0 && ` ${waiting === 1 ? '1 file saves' : `${waiting} files save`} when free.`}</p>
      <ul className="dlg-files tag-failed">
        {failed.map((f) => (
          <li key={f.name}>
            <span className="tag-failed-t">
              <span className="head"><span className="ell">{f.name}</span></span>
              <span className="does">{f.busy ? 'Saves when this file is free.' : f.reason}</span>
            </span>
            {!f.busy && <button type="button" className="pill small">Save in Coral</button>}
          </li>
        ))}
      </ul>
    </Dialog>
  )
}

/** The editor and the "not saved" dialog, over any page. */
export function TagEditor() {
  const [r, setR] = useAtom(tagEditorAtom)
  if (!r) return null
  const close = () => setR(null)
  // Only files that really can't be saved open the dialog.
  if (r.failed?.some((f) => !f.busy)) return <Failed r={r} close={close} />
  if (r.failed) return null
  return <TagDialog r={r} close={close} />
}
