import { useAtom } from 'jotai'
import { Fragment, useState } from 'react'
import { plural } from '../lib/format'
import { Cover } from './Cover'
import { Dialog } from './Dialog'
import { Page } from './Shell'
import * as I from './icons'
import { tagEditorAtom, type TagEditorRequest, type TagTab } from '../state/tagEditor'
import { artistCredits, baseName, creditLine, folderOf, formatPattern, patterns, readPattern, titleCredits, type TagFile } from './tagPattern'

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
const fileTitle = (f: TagFile) => f.tags.title ?? baseName(f.path)

/** The tags of the files: one row per name, with the value they share, or null when they differ. */
function rows(files: TagFile[]) {
  // Data other apps keep in tags (Serato's markers and the like) is kept as it is and not shown.
  // Coral's own fields always show, also when empty; then every other tag the files have.
  const keys = [...new Set([...known.map(([k]) => k), ...files.flatMap((f) => Object.keys(f.tags))])].filter((k) => known.some(([x]) => x === k) || files.every((f) => (f.tags[k] ?? '').length <= 256) && !k.startsWith('serato_'))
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
                <input id={`tag-${key}`} className="field tag-value" value={shown ?? ''} placeholder={shown === null ? 'Different values' : ''}
                  onChange={(e) => setEdits({ ...edits, [key]: e.target.value })} aria-describedby={line ? `reads-${key}` : undefined} />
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
      {!!r.unwritable && <p className="dlg-note"><I.Warning size={14} /> {r.unwritable === 1 ? '1 file is read-only. Its changes stay in Coral.' : `${r.unwritable} files are read-only. Their changes stay in Coral.`}</p>}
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
        <textarea className="field tag-pattern-field" aria-label="Pattern" value={value} onChange={(e) => onChange(e.target.value)} spellCheck={false} />
        <button type="button" className="pill small" aria-haspopup="menu" aria-expanded={menu} onClick={() => setMenu(!menu)}>Patterns<I.ChevronDown size={16} /></button>
      </div>
      {menu && (
        <div className="ctx-menu tag-patterns" role="menu" aria-label="Patterns">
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
      <p className="tag-example">{example}</p>
    </div>
  )
}

/** Draws a new name: folders secondary, replaced characters and empty tags marked. */
function Pieces({ text }: { text: ReturnType<typeof formatPattern> }) {
  const all = text.pieces
  return <>{all.map((p, i) => p.kind === 'empty' ? <span key={i} className="tag-mark empty" title={`${p.tag} is empty`}>∅</span>
    : p.kind === 'replaced' ? <span key={i} className="tag-mark">{p.text}</span> : <Fragment key={i}>{p.text}</Fragment>)}</>
}

/** File names from tags: every new name, and its folder, before anything changes. */
function RenamePane({ r, files }: { r: TagEditorRequest; files: TagFile[] }) {
  const [pattern, setPattern] = useState(r.pattern ?? patterns.rename.recent[0])
  const results = files.map((f) => {
    const out = formatPattern(pattern, f)
    const ext = baseName(f.path).slice(baseName(f.path).lastIndexOf('.'))
    const name = out.pieces.map((p) => p.text).join('') + ext
    return { f, out, path: name, folder: folderOf(name), file: baseName(name) }
  })
  const error = results.find((x) => x.out.error)?.out.error
  const first = results[0]
  const moves = results.filter((x) => x.folder && x.folder !== folderOf(x.f.path)).length
  const empties = [...new Set(results.flatMap((x) => x.out.empty))]
  const replaced = results.some((x) => x.out.replaced)
  return (
    <>
      <PatternField kind="rename" value={pattern} onChange={setPattern} open={r.patternsOpen}
        example={error ? <span className="error">{error}</span> : first && <>Example: {first.path}</>} />
      {!error && (
        <>
          {(moves > 0 || empties.length > 0 || replaced) && (
            <ul className="tag-notes">
              {moves > 0 && <li><I.Folder size={16} />{moves === files.length ? `All files move to a new folder. The cover image moves too.` : `${plural(moves, 'file')} move to a new folder.`}</li>}
              {empties.map((t) => {
                const n = results.filter((x) => x.out.empty.includes(t)).length
                return <li key={t} className="warn"><I.Warning size={16} />{t} is empty in {plural(n, 'file')}. ∅ marks where.</li>
              })}
              {replaced && <li className="warn"><I.Warning size={16} />Some tags have characters a name can’t have. They become “-”.</li>}
            </ul>
          )}
          <ul className="dlg-files tag-preview" aria-label="New names">
            {results.map(({ f, out, folder }, i) => (
              <Fragment key={f.path}>
                {folder !== results[i - 1]?.folder && (
                  <li className="tag-folder"><I.Folder size={16} /><span className="ell">{folder ? <Pieces text={{ ...out, pieces: out.pieces.slice(0, out.pieces.findLastIndex((p) => p.text.includes('/'))) }} /> : 'Music folder'}</span></li>
                )}
                <li>
                  <span className="head"><span className="ell"><Pieces text={{ ...out, pieces: out.pieces.slice(out.pieces.findLastIndex((p) => p.text.includes('/')) + 1) }} />{baseName(f.path).slice(baseName(f.path).lastIndexOf('.'))}</span></span>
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
        example={first && (first.values ? <>Example: {names.map((n, i) => `${tagName(n.toLowerCase())} “${first.values![i]}”`).join(' · ')}</> : <>Example: {baseName(first.f.path)} doesn’t fit.</>)} />
      {misses > 0 && <ul className="tag-notes"><li className="warn"><I.Warning size={16} />{misses === 1 ? '1 file doesn’t fit. It keeps its tags.' : `${misses} files don’t fit. They keep their tags.`}</li></ul>}
      <div className="tag-table-wrap">
        <table className="tag-table">
          <thead><tr>{names.map((n) => <th key={n}>{tagName(n.toLowerCase())}</th>)}</tr></thead>
          <tbody>
            {read.map(({ f, values }) => (
              <tr key={f.path}>
                {values ? values.map((v, i) => <td key={i} className="ell">{v}</td>)
                  : <td colSpan={names.length} className="miss"><span className="ell">{baseName(f.path)}</span><span className="tag-nofit">Doesn’t fit</span></td>}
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
        <Cover artwork={r.artwork} alt="Cover" className="tag-cover-art" />
        <div className="tag-cover-buttons">
          {r.artwork ? <><button type="button" className="pill small">Replace</button><button type="button" className="pill small">Remove</button></>
            : <button type="button" className="pill small">Add cover</button>}
        </div>
      </div>
      <p className="dlg-label" id="cover-where">Save to</p>
      <div role="radiogroup" aria-labelledby="cover-where" className="dlg-choices">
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

/** Option A: one dialog, the four jobs as tabs. */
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

/** Option B: a page with the files and their tags side by side. Rename, From names and Cover open as dialogs. */
function TagPage({ r, close }: { r: TagEditorRequest; close: () => void }) {
  const checked = r.checked ?? r.files.map((_, i) => i)
  const picked = r.files.filter((_, i) => checked.includes(i))
  const tool = r.tab && r.tab !== 'tags' ? r.tab : null
  const toolTitle = tool === 'rename' ? 'Rename files' : tool === 'names' ? 'Tags from file names' : 'Cover'
  return (
    <Page title="Edit tags">
      <h1 className="page-title">Edit tags</h1>
      <header className="tag-page-head">
        <Head r={r} n={r.files.length} />
        <div className="tag-page-buttons">
          <button type="button" className="pill small">Rename</button>
          <button type="button" className="pill small">From names</button>
          <button type="button" className="pill small">Cover</button>
        </div>
      </header>
      <div className="tag-page-cols">
        <div className="tag-files" role="group" aria-label="Files">
          <label className="dlg-choice tag-all">
            <input type="checkbox" checked={checked.length === r.files.length} readOnly />
            <span className="ell">{checked.length === r.files.length ? 'All files' : `${checked.length} of ${r.files.length} files`}</span>
          </label>
          {r.files.map((f, i) => (
            <label key={f.path} className={`dlg-choice tag-file${checked.includes(i) ? ' on' : ''}`}>
              <input type="checkbox" checked={checked.includes(i)} readOnly />
              <span className="tag-file-t"><span className="ell">{fileTitle(f)}</span><small className="ell">{baseName(f.path)}</small></span>
            </label>
          ))}
        </div>
        <div className="tag-side">
          <h2 className="td-label">{picked.length === 1 ? fileTitle(picked[0]) : `Tags of ${plural(picked.length, 'file')}`}</h2>
          <TagList r={r} files={picked} />
          <div className="tag-side-buttons">
            <SaveTo value={r.saveTo ?? 'files'} />
            <button type="button" className="pill text" onClick={close}>Cancel</button>
            <button type="button" className="pill text accent">Save</button>
          </div>
        </div>
      </div>
      {tool && (
        <Dialog title={toolTitle} onCancel={close} onConfirm={close} confirm={confirmLabel(tool, picked.length)} className="tag-editor"
          aside={tool === 'names' && <SaveTo value={r.saveTo ?? 'files'} />}>
          <Head r={r} n={picked.length} />
          <div className="tag-body"><Pane tab={tool} r={r} files={picked} /></div>
        </Dialog>
      )}
    </Page>
  )
}

/** After saving, when some files failed: each with its reason. The others are saved. */
function Failed({ r, close }: { r: TagEditorRequest; close: () => void }) {
  const failed = r.failed ?? []
  const saved = r.files.length - failed.length
  return (
    <Dialog title={`${plural(failed.length, 'file')} not saved`} onCancel={close} onConfirm={close} confirm="Save in Coral" cancelLabel="Close" className="files">
      <p className="dlg-body">{plural(saved, 'file')} saved.</p>
      <ul className="dlg-files">
        {failed.map((f) => (
          <li key={f.name}>
            <span className="head"><span className="ell">{f.name}</span></span>
            <span className="does">{f.reason}</span>
          </li>
        ))}
      </ul>
    </Dialog>
  )
}

/** The dialog option and the "not saved" dialog, over any page. */
export function TagEditor() {
  const [r, setR] = useAtom(tagEditorAtom)
  if (!r) return null
  const close = () => setR(null)
  if (r.failed) return <Failed r={r} close={close} />
  return r.option === 'dialog' ? <TagDialog r={r} close={close} /> : null
}

/** The page option, at /edit-tags. */
export function TagEditorPage() {
  const [r, setR] = useAtom(tagEditorAtom)
  if (!r || r.option !== 'page' || r.failed) return <Page title="Edit tags"><h1 className="page-title">Edit tags</h1></Page>
  return <TagPage r={r} close={() => setR(null)} />
}
