import { useAtom } from 'jotai'
import { Fragment, useState } from 'react'
import { andList, plural } from '../lib/format'
import { Cover } from './Cover'
import { CoverDialog, CoverPicker, useCoverDrop, type CoverChange } from './CoverEditor'
import { Dialog } from './Dialog'
import * as I from './icons'
import { tagEditorAtom, type TagEditorRequest, type TagTab } from '../state/tagEditor'
import { noCleanup, type Case, type Cleanup, type Swap } from './tagCleanup'
import { artistCredits, baseName, bestPattern, bestRename, keyOf, type Piece, folderOf, formatPattern, patterns, readPattern, titleCredits, type TagFile } from './tagPattern'

/*
 * DESIGN ONLY (task 463): the tag editor as the user approved it: one dialog with four tabs, drawn from the files given
 * to openTagEditor. Nothing is saved yet.
 */

/** Every tag a scan stores: each always has its place, also when it is empty. Any other tag shows its own name. */
const known: [string, string][] = [
  ['title', 'Title'], ['artist', 'Artist'], ['album', 'Album'], ['album_artist', 'Album artist'], ['date', 'Year'],
  ['genre', 'Genre'], ['label', 'Label'], ['catalognumber', 'Catalogue number'], ['track', 'Track number'], ['tracktotal', 'Total tracks'],
  ['disc', 'Disc number'], ['disctotal', 'Total discs'], ['initialkey', 'Key'], ['bpm', 'BPM'], ['isrc', 'ISRC'], ['upc', 'UPC'], ['compilation', 'Compilation'], ['comment', 'Comment'],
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

/** Data another app keeps in a tag (Serato's cue points, beat grid and waveform): "application/…" as base64. */
const isData = (v: string | null | undefined) => !!v && /^YXBwbGljYXRpb24v/.test(v.trim())

/** How many columns a value needs under Other tags. By what the files hold, so a field doesn't jump while you type. */
function room(k: string, files: TagFile[]) {
  const longest = Math.max(...files.map((f) => (f.tags[k] ?? '').length))
  return longest > 40 ? 'x3' : longest > 16 ? 'x2' : ''
}

type Edits = Record<string, string>

/** One field for all files, or for one (of). Its name sits above it, small. */
function Field({ k, files, edits, set, of, quiet, label, end }: {
  k: string; files: TagFile[]; edits: Edits; set: (key: string, value: string) => void; of?: TagFile; quiet?: boolean; label?: string; end?: React.ReactNode
}) {
  const id = of ? `${of.path}|${k}` : k
  const values = new Set((of ? [of] : files).map((f) => f.tags[k] ?? ''))
  const was = values.size === 1 ? [...values][0] : null
  const shown = edits[id] ?? was
  const changed = edits[id] !== undefined && edits[id] !== was
  const name = label ?? tagName(k)
  const data = isData(was) || (was === null && files.some((f) => isData(f.tags[k])))
  const props = {
    readOnly: data, title: data ? 'Data of another app, for example Serato' : undefined,
    id: `tag-${id}`, value: shown ?? '', spellCheck: false, 'data-no-focus': files.length > 1 ? '' : undefined, 'aria-label': of ? `${name}, ${baseName(of.path)}` : name,
    placeholder: shown === null ? 'Different values' : '', className: `te-in${changed ? ' changed' : ''}${of && k === 'artist' && shown === (edits.album_artist ?? of.tags.album_artist) ? ' plain' : ''}`,
    onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => set(id, e.target.value),
  }
  return (
    <label className={`te-field te-${k.replace(/[^a-z]/g, '')}${data ? ' data' : ''}${data || isLong(shown) ? ' wide' : ` ${room(k, files)}`}`}>
      {!quiet && <span className="te-name">{name}</span>}
      {isLong(shown) && !data ? <textarea {...props} /> : end ? <span className="te-with"><input {...props} />{end}</span> : <input {...props} />}
    </label>
  )
}

/** The guests and remixers Coral finds in a title and an artist, as small square pills beside the main artist. */
function Roles({ f, edits, single }: { f: TagFile; edits: Edits; single: boolean }) {
  const get = (k: string) => edits[single ? k : `${f.path}|${k}`] ?? f.tags[k] ?? ''
  const credits = [...artistCredits(get('artist')), ...titleCredits(get('title'))].filter((c) => c.role !== 'Main')
  return credits.length ? <span className="te-roles">{credits.map((c) => <span key={c.role + c.name} className="te-role"><i>{c.role}</i>{c.name}</span>)}</span> : null
}

/** Compilation: a checkbox, half ticked when the files differ. */
function Compilation({ files, edits, set }: { files: TagFile[]; edits: Edits; set: (key: string, value: string) => void }) {
  const values = new Set(files.map((f) => /^(1|true)$/i.test(f.tags.compilation ?? '')))
  const mixed = edits.compilation === undefined && values.size > 1
  const on = edits.compilation === undefined ? values.has(true) && !mixed : edits.compilation === '1'
  return (
    <label className="te-field te-check">
      <input type="checkbox" data-no-focus="" checked={on} ref={(e) => { if (e) e.indeterminate = mixed }} onChange={(e) => set('compilation', e.target.checked ? '1' : '')} />
      <span>Compilation</span>
    </label>
  )
}

function TagsPane({ files, edits, set }: { files: TagFile[]; edits: Edits; set: (key: string, value: string) => void }) {
  const [added, setAdded] = useState<number[]>([])
  const single = files.length === 1
  const field = (k: string) => <Field key={k} k={k} files={files} edits={edits} set={set} />
  const others = rows(files).map((x) => x.key).filter((k) => !known.some(([n]) => n === k))
    // Short ones first, then long text, then other apps' data: each of those has a line of its own.
    .map((k) => ({ k, rank: files.some((f) => isData(f.tags[k])) ? 2 : files.some((f) => isLong(f.tags[k] ?? null)) ? 1 : 0 }))
    .sort((x, y) => x.rank - y.rank).map((x) => x.k)
  return (
    <>
      <div className={`te-grid${single ? ' single' : ''}`}>
        {single && <>{field('title')}<Field k="artist" files={files} edits={edits} set={set} end={<Roles f={files[0]} edits={edits} single />} /></>}
        {field('album')}{field('album_artist')}
        {field('date')}{field('genre')}{field('label')}{field('catalognumber')}
        {single && field('track')}{field('tracktotal')}{field('disc')}{field('disctotal')}
        {single && <>{field('initialkey')}{field('bpm')}{field('isrc')}</>}
        {field('upc')}
        <Compilation files={files} edits={edits} set={set} />
        {field('comment')}
      </div>
      {!single && (
        <section className="te-tracks" aria-label="Tracks">
          <div className="te-tr te-th" aria-hidden="true"><span>#</span><span>Title</span><span>Artist</span><span>Key</span><span>BPM</span><span>ISRC</span></div>
          {files.map((f) => (
            <div className="te-tr" key={f.path}>
              <Field k="track" of={f} files={files} edits={edits} set={set} quiet />
              <Field k="title" of={f} files={files} edits={edits} set={set} quiet />
              <Field k="artist" of={f} files={files} edits={edits} set={set} quiet end={<Roles f={f} edits={edits} single={false} />} />
              {['initialkey', 'bpm', 'isrc'].map((k) => <Field key={k} k={k} of={f} files={files} edits={edits} set={set} quiet />)}
            </div>
          ))}
        </section>
      )}
      <section className="te-others" aria-label="Other tags">
        {(others.length > 0 || added.length > 0) && <h3>Other tags</h3>}
        <div className="te-grid more">
          {others.map(field)}
          {added.map((n) => (
            <span className="te-field te-new" key={n}>
              <input className="te-name-in" placeholder="Name" aria-label="Tag name" autoFocus />
              <input className="te-in" placeholder="Value" aria-label="Value" />
            </span>
          ))}
        </div>
        <button type="button" className="te-add" onClick={() => setAdded([...added, added.length])}><I.Plus size={16} />Add tag</button>
      </section>
    </>
  )
}

/** Where tag changes go. Shown left of the dialog's buttons. */
function SaveTo({ value, folder }: { value: 'files' | 'folder' | 'coral'; folder?: boolean }) {
  const [picked, setV] = useState(value)
  // Folder is for a cover only: on the other tabs it means the files.
  const v = picked === 'folder' && !folder ? 'files' : picked
  return (
    <span className="tag-saveto">
      <span id="saveto-label">Save to</span>
      <span className="segmented" role="radiogroup" aria-labelledby="saveto-label">
        <button type="button" role="radio" aria-checked={v === 'files'} aria-pressed={v === 'files'} onClick={() => setV('files')}>Files</button>
        {folder && <button type="button" role="radio" aria-checked={v === 'folder'} aria-pressed={v === 'folder'} onClick={() => setV('folder')}>Folder</button>}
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
      <div className="te-template">
        <label className="te-name" htmlFor="te-template">Template</label>
        <button type="button" aria-haspopup="menu" aria-expanded={menu} onClick={() => setMenu(!menu)}>Templates<I.ChevronDown size={14} /></button>
      </div>
      <textarea id="te-template" className="te-in tag-pattern-field" value={value} onChange={(e) => onChange(e.target.value)} spellCheck={false} />
      {menu && (
        <div className="ctx-menu tag-patterns" role="menu" aria-label="Templates">
          {list.recent.length > 0 && (
            <>
              <div className="hdr">Recent</div>
              {list.recent.map((p) => <button key={p} type="button" role="menuitem" onClick={() => pick(p)}><span className="label">{p}</span></button>)}
              <div className="sep" />
              <div className="hdr">Ready-made</div>
            </>
          )}
          {list.ready.map(([label, p]) => (
            <button key={p} type="button" role="menuitem" onClick={() => pick(p)} className="two">
              <span className="label">{label}</span><span className="tag-p ell">{p}</span>
            </button>
          ))}
        </div>
      )}
      {example && <div className="tag-example">{example}</div>}
    </div>
  )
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
/** What a template makes of each file. blocked: a tag it needs is empty, so the file keeps its name. */
function renames(pattern: string, files: TagFile[]) {
  const results = files.map((f) => {
    const out = formatPattern(pattern, f)
    const now = baseName(f.path)
    const parts = splitPath(out.pieces)
    const folder = parts.folder.map((p) => p.text).join('')
    const name = parts.file.map((p) => p.text).join('') + now.slice(now.lastIndexOf('.'))
    const blocked = out.empty.length > 0
    const moves = !blocked && !!folder && !`/${folderOf(f.path).replaceAll('\\', '/')}`.endsWith(`/${folder}`)
    return { f, now, name, folder: blocked ? '' : folder, blocked, needs: out.empty, moves, changes: !blocked && (moves || name !== now), replaced: out.replaced }
  })
  // Two files can't share a name in one folder, and a name can't be blank. Windows and macOS ignore case.
  const target = (x: (typeof results)[number]) => (x.blocked ? x.f.path : `${x.folder || folderOf(x.f.path)}/${x.name}`).replaceAll('\\', '/').toLowerCase()
  const blank = results.some((x) => !x.blocked && !x.name.slice(0, x.name.lastIndexOf('.')).trim())
  const error = files.map((f) => formatPattern(pattern, f).error).find(Boolean)
    ?? (blank ? 'The template gives no file name.' : new Set(results.map(target)).size < results.length ? 'Some files would get the same name.' : undefined)
  return { results, error, count: error ? 0 : results.filter((x) => x.changes).length }
}

/** "Album artist, album & track are empty" */
function needsLine(names: string[]) {
  const text = andList(names.map((n) => tagName(keyOf(n)).toLowerCase()))
  return `${text[0].toUpperCase()}${text.slice(1)} ${names.length === 1 ? 'is' : 'are'} empty`
}

function RenamePane({ files, pattern, setPattern, open }: { files: TagFile[]; pattern: string; setPattern: (p: string) => void; open?: boolean }) {
  const { results, error } = renames(pattern, files)
  const moves = results.filter((x) => x.moves).length
  // No file has what the template needs: one error under the template. Only some: a note on their rows.
  const stuck = !error && results.every((x) => x.blocked)
  const problem = error ?? (stuck ? `${needsLine([...new Set(results.flatMap((x) => x.needs))])}. Fill in the tag first, or change the template.` : null)
  return (
    <>
      <PatternField kind="rename" value={pattern} onChange={setPattern} open={open}
        example={problem ? <span className="error" role="alert"><I.Warning size={16} />{problem}</span> : null} />
      {!error && (
        <>
          <ul className="dlg-files tag-preview" aria-label="New names">
            {results.map((x, i) => (
              <Fragment key={x.f.path}>
                {x.folder && x.folder !== results[i - 1]?.folder && <li className="tag-folder"><I.Folder size={16} /><span className="ell">{x.folder}</span></li>}
                <li className={x.blocked || x.name === x.now ? 'same' : ''}>
                  <span className="head"><span className="ell">{x.blocked ? x.now : x.name}</span></span>
                  <span className={`from ell${x.blocked && !stuck ? ' needs' : ''}`}>{x.blocked ? (stuck ? 'Keeps its name' : needsLine(x.needs)) : x.name === x.now ? 'Same name' : `Now ${x.now}`}</span>
                </li>
              </Fragment>
            ))}
          </ul>
          {moves > 0 && <p className="dlg-note">{files.length === 1 ? 'The file moves to this folder.' : 'The files move to this folder, with the cover image.'}</p>}
          {results.some((x) => x.changes) && <p className="dlg-note">Other apps, such as Rekordbox, lose renamed files.</p>}
        </>
      )}
    </>
  )
}

/** Tags from file names: what each file gives, before anything changes. */
const cases: [Case, string][] = [['keep', 'As is'], ['title', 'Title Case'], ['sentence', 'Sentence case'], ['lower', 'lower'], ['upper', 'UPPER']]

/** Find and replace, as many as needed, and the casing. The list under it shows the result at once. */
function CleanupRow({ value, onChange }: { value: Cleanup; onChange: (c: Cleanup) => void }) {
  const { swaps } = value
  const set = (i: number, change: Partial<Swap>) => onChange({ ...value, swaps: swaps.map((s, j) => (j === i ? { ...s, ...change } : s)) })
  return (
    <div className="te-clean">
      <div className="te-swaps">
        <span className="te-name">Find</span><span className="te-name">Replace with</span><span />
        {swaps.map((s, i) => (
          <Fragment key={i}>
            <input className="te-in" data-no-focus="" aria-label="Find" value={s.find} spellCheck={false} onChange={(e) => set(i, { find: e.target.value })} />
            <input className="te-in" data-no-focus="" aria-label="Replace with" value={s.replace} spellCheck={false} placeholder={s.find ? 'Nothing' : ''} onChange={(e) => set(i, { replace: e.target.value })} />
            {i === swaps.length - 1
              ? <button type="button" className="icon-btn" aria-label="Add another" disabled={!s.find} onClick={() => onChange({ ...value, swaps: [...swaps, { find: '', replace: '' }] })}><I.Plus size={16} /></button>
              : <button type="button" className="icon-btn" aria-label="Remove" onClick={() => onChange({ ...value, swaps: swaps.filter((_, j) => j !== i) })}><I.Close size={16} /></button>}
          </Fragment>
        ))}
      </div>
      <div className="te-case">
        <span className="te-name" id="te-case">Case</span>
        <span className="segmented" role="radiogroup" aria-labelledby="te-case">
          {cases.map(([c, label]) => <button key={c} type="button" role="radio" aria-checked={value.case === c} aria-pressed={value.case === c} onClick={() => onChange({ ...value, case: c })}>{label}</button>)}
        </span>
      </div>
    </div>
  )
}

function NamesPane({ files, pattern, setPattern, open, cleanup, setCleanup }: {
  files: TagFile[]; pattern: string; setPattern: (p: string) => void; open?: boolean; cleanup: Cleanup; setCleanup: (c: Cleanup) => void
}) {
  const read = files.map((f) => ({ f, ...readPattern(pattern, f, cleanup) }))
  const names = read[0]?.names ?? []
  const misses = read.filter((x) => !x.values).length
  return (
    <>
      <PatternField kind="names" value={pattern} onChange={setPattern} open={open}
        example={null} />
      <CleanupRow value={cleanup} onChange={setCleanup} />
      {misses > 0 && <ul className="tag-notes"><li className="warn"><I.Warning size={16} />{misses === 1 ? 'Template cannot be applied to 1 file, it does not match' : `Template cannot be applied to ${misses} files, they do not match`}</li></ul>}
      <div className="tag-table-wrap">
        <table className="tag-table">
          <thead><tr>{names.map((n) => <th key={n} className={keyOf(n) === 'date' ? 'short date' : shortTags.has(keyOf(n)) ? 'short' : ''}>{tagName(keyOf(n))}</th>)}</tr></thead>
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

/** 01 and 1 are the same number. */
const sameValue = (a: string, b: string) => a === b || (/^\d+$/.test(a) && /^\d+$/.test(b) && Number(a) === Number(b))

/** Tags that hold a number or a key: their column is narrow, the names get the room. */
const shortTags = new Set(['track', 'tracktotal', 'disc', 'disctotal', 'date', 'bpm', 'initialkey'])

const tabs: [TagTab, string][] = [['tags', 'Tags'], ['rename', 'Tag to filename'], ['names', 'Filename to tag'], ['cover', 'Cover']]

function confirmLabel(tab: TagTab, n: number) {
  if (tab === 'rename') return n ? `Rename ${plural(n, 'file')}` : 'Rename'
  if (tab === 'cover') return 'Save cover'
  return 'Save'
}

/** The editor: one dialog, the four jobs as tabs. */
function TagDialog({ r, close }: { r: TagEditorRequest; close: () => void }) {
  const [tab, setTab] = useState<TagTab>(r.tab ?? 'tags')
  const [edits, setEdits] = useState<Edits>(r.edits ?? {})
  const [cover, setCover] = useState<CoverChange>()
  const over = useCoverDrop((c) => { setCover(c); setTab('cover') })
  const files = r.files
  const [pattern, setPattern] = useState(() => r.pattern ?? bestRename(r.files))
  const count = renames(pattern, files).count
  const [namesPattern, setNamesPattern] = useState(() => r.pattern ?? bestPattern(r.files))
  const [cleanup, setCleanup] = useState(noCleanup)
  // Something to save: at least one file fits the template, and a tag in it would change.
  const reads = files.some((f) => { const x = readPattern(namesPattern, f, cleanup); return x.values?.some((v, i) => !sameValue(v, f.tags[keyOf(x.names[i])] ?? '')) })
  const artist = new Set(files.map((f) => f.tags.album_artist || f.tags.artist || ''))
  const changed = Object.keys(edits).length > 0
  return (
    <Dialog step="Edit tags" title={r.title} onCancel={close} onConfirm={close} confirm={confirmLabel(tab, count)} className={`tag-editor${files.length > 1 ? ' many' : ''}`} confirmDisabled={(tab === 'tags' && !changed) || (tab === 'cover' && cover === undefined) || (tab === 'rename' && !count) || (tab === 'names' && !reads)}
      aside={tab !== 'rename' && <SaveTo value={r.saveTo ?? 'files'} folder={tab === 'cover'} />}>
      <p className="te-sub ell">{[artist.size === 1 ? [...artist][0] : null, plural(files.length, 'file')].filter(Boolean).join(' · ')}</p>
      <button type="button" className="te-cover" aria-label="Cover" onClick={() => setTab('cover')}>
        {cover ? <img src={cover.url} alt="" className="te-cover-art" /> : <Cover artwork={cover === null ? null : r.artwork} alt="" size="small" className="te-cover-art" />}
      </button>
      {over && tab !== 'cover' && <div className="te-drop"><I.Pencil size={22} />Drop it to make it the cover</div>}
      <div className="segmented tag-tabs" role="group" aria-label="Edit">
        {tabs.map(([t, label]) => <button key={t} type="button" aria-pressed={tab === t} onClick={() => setTab(t)}>{label}</button>)}
      </div>
      <div className="tag-body">
        {/* Always there, unseen on the other tabs: the dialog keeps the size its tags need, so the buttons never move. */}
        <div className="te-pane" inert={tab !== 'tags'} data-hidden={tab !== 'tags' || undefined}><TagsPane files={files} edits={edits} set={(k, v) => setEdits({ ...edits, [k]: v })} /></div>
        {tab !== 'tags' && (
          <div className="te-pane">
            {tab === 'rename' && <RenamePane files={files} pattern={pattern} setPattern={setPattern} open={r.patternsOpen} />}
            {tab === 'names' && <NamesPane files={files} pattern={namesPattern} setPattern={setNamesPattern} open={r.patternsOpen} cleanup={cleanup} setCleanup={setCleanup} />}
            {tab === 'cover' && <CoverPicker artwork={r.artwork} change={cover} set={setCover} over={over} />}
          </div>
        )}
      </div>
    </Dialog>
  )
}

/**
 * After saving, when some files can't be saved (read-only, a format Coral can't write, a drive that is gone): each
 * with its reason and "Save in Coral". A file that is playing or in use isn't mentioned anywhere: it counts as saved,
 * and Coral writes it by itself as soon as it is free.
 */
function Failed({ r, close }: { r: TagEditorRequest; close: () => void }) {
  const stuck = (r.failed ?? []).filter((f) => !f.busy)
  const saved = r.files.length - stuck.length
  return (
    <Dialog title={`${plural(stuck.length, 'file')} not saved`} onCancel={close} onConfirm={close} confirm="Done" single="confirm" className="files">
      <p className="dlg-body">{plural(saved, 'file')} saved.</p>
      <ul className="dlg-files tag-failed">
        {stuck.map((f) => (
          <li key={f.name}>
            <span className="tag-failed-t">
              <span className="head"><span className="ell">{f.name}</span></span>
              <span className="does">{f.reason}</span>
            </span>
            <button type="button" className="pill small">Save in Coral</button>
          </li>
        ))}
      </ul>
    </Dialog>
  )
}

/** The editor and the "not saved" dialog, over any page. */
export function TagEditor() {
  const [r, setR] = useAtom(tagEditorAtom)
  if (!r) return <CoverDialog saveTo={<SaveTo value="files" folder />} />
  const close = () => setR(null)
  // Only files that really can't be saved open the dialog.
  if (r.failed?.some((f) => !f.busy)) return <Failed r={r} close={close} />
  if (r.failed) return null
  return <TagDialog r={r} close={close} />
}
