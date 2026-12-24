import { getDefaultStore, useAtom, useAtomValue } from 'jotai'
import { Fragment, useEffect, useRef, useState } from 'react'
import { andList, plural } from '../lib/format'
import { Cover } from './Cover'
import { CoverDialog, CoverPicker, useCoverDrop, type CoverChange } from './CoverEditor'
import { Dialog } from './Dialog'
import * as I from './icons'
import { notSavedAtom, openTagEditor, showNotSaved, tagEditorAtom, type TagEditorRequest, type TagTab } from '../state/tagEditor'
import { useDelayed } from '../lib/hooks'
import { notSaved, previewNames, readTags, savingAtom, savingText, withProgress, type Saving, previewRename, readCredits, rememberNameTemplate, renameFiles, saveCover, savedToast, saveTags, type NamesPreview, type RenamePreview, type SaveResult, type SaveTo as Target, type TrackChanges } from '../lib/tagEditing'
import { dismissToast, showToast } from '../state/toast'
import { noCleanup, type Case, type Cleanup, type Swap } from './tagCleanup'
import { artistCredits, baseName, bestPattern, bestRename, keyOf, type Piece, folderOf, formatPattern, patterns, readPattern, titleCredits, type Credit, type TagFile } from './tagPattern'

/*
 * The tag editor (admins): one dialog with four tabs, drawn from the files openTagEditor gets from the server. Every
 * save goes to the server, which writes the files safely or keeps the change only in Coral.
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

/** A file's own key in edits and lists: its track (two music folders may hold the same path). */
const fileKey = (f: TagFile) => f.id ?? f.path

/** One field for all files, or for one (of). Its name sits above it, small. */
function Field({ k, files, edits, set, of, quiet, label, end }: {
  k: string; files: TagFile[]; edits: Edits; set: (key: string, value: string) => void; of?: TagFile; quiet?: boolean; label?: string; end?: React.ReactNode
}) {
  const id = of ? `${fileKey(of)}|${k}` : k
  const values = new Set((of ? [of] : files).map((f) => f.tags[k] ?? ''))
  const was = values.size === 1 ? [...values][0] : null
  const shown = edits[id] ?? was
  const changed = edits[id] !== undefined && edits[id] !== was
  const name = label ?? tagName(k)
  const data = isData(was) || (was === null && files.some((f) => isData(f.tags[k])))
  const long = isLong(was) || files.some((f) => isLong(f.tags[k] ?? null))
  const several = Math.max(1, ...(of ? [of] : files).map((f) => f.counts?.[k] ?? 1))
  const props = {
    readOnly: data, title: data ? 'Data of another app, for example Serato' : undefined,
    id: `tag-${id}`, value: shown ?? '', spellCheck: false, 'data-no-focus': files.length > 1 ? '' : undefined, 'aria-label': of ? `${name}, ${baseName(of.path)}` : name,
    placeholder: shown === null ? 'Different values' : '', className: `te-in${changed ? ' changed' : ''}${of && k === 'artist' && shown === (edits.album_artist ?? of.tags.album_artist) ? ' plain' : ''}`,
    onChange: (e: React.ChangeEvent<HTMLInputElement | HTMLTextAreaElement>) => set(id, e.target.value),
  }
  return (
    <label className={`te-field te-${k.replace(/[^a-z]/g, '')}${data ? ' data' : ''}${data || long ? ' wide' : ` ${room(k, files)}`}`}>
      {/* A field the file stores several times: its values are joined, kept as stored unless edited */}
      {!quiet && <span className="te-name">{name}{several > 1 && <> · {several} values</>}</span>}
      {/* Long by what the file holds, never by what is typed: typing must not swap the field and lose the focus */}
      {long && !data ? <textarea {...props} /> : end ? <span className="te-with"><input {...props} />{end}</span> : <input {...props} />}
    </label>
  )
}

/** The guests and remixers Coral finds in a title and an artist, as small square pills beside the main artist. */
function Roles({ f, edits, single }: { f: TagFile; edits: Edits; single: boolean }) {
  const get = (k: string) => edits[single ? k : `${fileKey(f)}|${k}`] ?? f.tags[k] ?? ''
  const artist = get('artist')
  const title = get('title')
  // Drawn at once from the same rules, then from the server, which knows the admin's never-split names
  const [credits, setCredits] = useState<Credit[]>(() => [...artistCredits(artist), ...titleCredits(title)])
  useEffect(() => {
    let live = true
    const wait = setTimeout(() => void readCredits(artist, title).then((c) => { if (live) setCredits(c as Credit[]) }), 250)
    return () => { live = false; clearTimeout(wait) }
  }, [artist, title])
  const shown = credits.filter((c) => c.role !== 'Main')
  return shown.length ? <span className="te-roles">{shown.map((c) => <span key={c.role + c.name} className="te-role"><i>{c.role}</i>{c.name}</span>)}</span> : null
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

/** A tag added with "Add tag": its name and value. */
export type NewTag = { name: string; value: string }

function TagsPane({ files, edits, set, added, setAdded }: {
  files: TagFile[]; edits: Edits; set: (key: string, value: string) => void; added: NewTag[]; setAdded: (a: NewTag[]) => void
}) {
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
            <div className="te-tr" key={fileKey(f)}>
              <Field k="track" of={f} files={files} edits={edits} set={set} quiet />
              <Field k="title" of={f} files={files} edits={edits} set={set} quiet />
              <Field k="artist" of={f} files={files} edits={edits} set={set} quiet end={<Roles f={f} edits={edits} single={false} />} />
              {['initialkey', 'bpm', 'isrc'].map((k) => <Field key={k} k={k} of={f} files={files} edits={edits} set={set} quiet />)}
            </div>
          ))}
        </section>
      )}
      <section className="te-others" aria-label="Other tags">
        {(others.length > 0 || added.length > 0 || files.some((f) => f.appData?.length)) && <h3>Other tags</h3>}
        <div className="te-grid more">
          {others.map(field)}
          {added.map((n, i) => (
            <span className="te-field te-new" key={i}>
              <input className="te-name-in" placeholder="Name" aria-label="Tag name" autoFocus value={n.name} spellCheck={false}
                onChange={(e) => setAdded(added.map((x, j) => (j === i ? { ...x, name: e.target.value } : x)))} />
              <input className="te-in" placeholder="Value" aria-label="Value" value={n.value} spellCheck={false}
                onChange={(e) => setAdded(added.map((x, j) => (j === i ? { ...x, value: e.target.value } : x)))} />
            </span>
          ))}
          {/* Other apps' data, one line each, read-only: a save keeps it byte for byte */}
          {[...new Set(files.flatMap((f) => (f.appData ?? []).map((a) => a.name)))].map((name) => (
            <label className="te-field data wide" key={`data-${name}`}>
              <span className="te-name">{name}</span>
              <input className="te-in" readOnly value="Data of another app, for example Serato" title="Data of another app, for example Serato" data-no-focus="" />
            </label>
          ))}
        </div>
        <button type="button" className="te-add" onClick={() => setAdded([...added, { name: '', value: '' }])}><I.Plus size={16} />Add tag</button>
      </section>
    </>
  )
}

/** Where tag changes go. Shown left of the dialog's buttons. */
export function SaveTo({ value, onChange: setV, folder }: { value: Target; onChange: (v: Target) => void; folder?: boolean }) {
  // Folder is for a cover only: on the other tabs it means the files.
  const v = value === 'folder' && !folder ? 'files' : value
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
function PatternField({ kind, value, onChange, menu, setMenu, example }: {
  kind: 'rename' | 'names'; value: string; onChange: (v: string) => void; menu: boolean; setMenu: (open: boolean) => void; example: React.ReactNode
}) {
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
/**
 * The server's answer for what the user typed now, a moment after they stop typing; null until it comes. The panes
 * draw from the same rules at once, then from this: the server also sees the files already in each folder.
 */
function usePreview<T>(on: boolean, key: string, load: () => Promise<T>) {
  const [answer, setAnswer] = useState<{ key: string; data: T } | null>(null)
  const latest = useRef(load)
  useEffect(() => { latest.current = load })
  useEffect(() => {
    if (!on) return
    let live = true
    const wait = setTimeout(() => void latest.current().then((data) => { if (live) setAnswer({ key, data }) }).catch(() => undefined), 250)
    return () => { live = false; clearTimeout(wait) }
  }, [on, key])
  return answer?.key === key ? answer.data : null
}

function renames(pattern: string, files: TagFile[], server?: RenamePreview | null) {
  const local = localRenames(pattern, files)
  if (!server) return local
  const results = local.results.map((x) => {
    const s = server.files.find((r) => r.trackId === x.f.id)
    return s ? { ...x, now: s.now, name: s.name, folder: s.folder, blocked: s.blocked, needs: s.needs, moves: s.moves, changes: s.changes } : x
  })
  return { results, error: server.error ?? undefined, count: server.count }
}

function localRenames(pattern: string, files: TagFile[]) {
  const results = files.map((f) => {
    const out = formatPattern(pattern, f)
    const now = baseName(f.path)
    const parts = splitPath(out.pieces)
    // As the server cleans them: no characters a name can't have, no spaces at the ends of a part, no dots at its end
    // eslint-disable-next-line no-control-regex
    const clean = (t: string) => t.replace(/[\\:*?"<>|\u0000-\u001f]/g, '-').trim().replace(/[. ]+$/, '')
    const folder = parts.folder.map((p) => p.text).join('').split('/').map(clean).join('/')
    const name = clean(parts.file.map((p) => p.text).join('')) + now.slice(now.lastIndexOf('.'))
    const blocked = out.empty.length > 0
    const moves = !blocked && !!folder && !`/${folderOf(f.path).replaceAll('\\', '/')}`.endsWith(`/${folder}`)
    return { f, now, name, folder: blocked ? '' : folder, blocked, needs: out.empty, moves, changes: !blocked && (moves || name !== now), replaced: out.replaced }
  })
  // Two files can't share a name in one folder, and a name can't be blank. Windows and macOS ignore case.
  const target = (x: (typeof results)[number]) => (x.blocked ? x.f.path : `${x.folder || folderOf(x.f.path)}/${x.name}`).replaceAll('\\', '/').toLowerCase()
  const blank = results.some((x) => !x.blocked && (!x.name.slice(0, x.name.lastIndexOf('.')).trim() || (!!x.folder && x.folder.split('/').includes(''))))
  // Names Windows keeps for devices, with any extension (the server refuses them too)
  const reserved = results.filter((x) => !x.blocked).flatMap((x) => [...(x.folder ? x.folder.split('/') : []), x.name.slice(0, x.name.lastIndexOf('.'))])
    .map((part) => part.split('.')[0].trim()).find((part) => /^(CON|PRN|AUX|NUL|COM[0-9¹²³]|LPT[0-9¹²³])$/i.test(part))
  const error = files.map((f) => formatPattern(pattern, f).error).find(Boolean)
    ?? (blank ? 'The template gives no file name.' : reserved ? `Windows cannot use ${reserved} as a name.`
      : new Set(results.map(target)).size < results.length ? 'Some files would get the same name.' : undefined)
  return { results, error, count: error ? 0 : results.filter((x) => x.changes).length }
}

/** "Album artist, album & track are empty" */
function needsLine(names: string[]) {
  const text = andList(names.map((n) => tagName(keyOf(n)).toLowerCase()))
  return `${text[0].toUpperCase()}${text.slice(1)} ${names.length === 1 ? 'is' : 'are'} empty`
}

function RenamePane({ files, pattern, setPattern, menu, setMenu, server }: {
  files: TagFile[]; pattern: string; setPattern: (p: string) => void; menu: boolean; setMenu: (open: boolean) => void; server: RenamePreview | null
}) {
  const { results, error } = renames(pattern, files, server)
  const moves = results.filter((x) => x.moves).length
  // No file has what the template needs: one error under the template. Only some: a note on their rows.
  const stuck = !error && results.every((x) => x.blocked)
  const problem = error ?? (stuck ? `${needsLine([...new Set(results.flatMap((x) => x.needs))])}. Fill in the tag first, or change the template.` : null)
  return (
    <>
      <PatternField kind="rename" value={pattern} onChange={setPattern} menu={menu} setMenu={setMenu}
        example={problem ? <span className="error" role="alert"><I.Warning size={16} />{problem}</span> : null} />
      {!error && (
        <>
          <ul className="dlg-files tag-preview" aria-label="New names">
            {results.map((x, i) => (
              <Fragment key={fileKey(x.f)}>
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
          {server?.cueFiles && results.some((x) => x.changes) && <p className="dlg-note">Coral does not change .cue files.</p>}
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

function NamesPane({ files, pattern, setPattern, menu, setMenu, cleanup, setCleanup, server }: {
  files: TagFile[]; pattern: string; setPattern: (p: string) => void; menu: boolean; setMenu: (open: boolean) => void; cleanup: Cleanup; setCleanup: (c: Cleanup) => void
  server: NamesPreview | null
}) {
  const read = files.map((f) => {
    const local = readPattern(pattern, f, cleanup)
    const s = server?.files.find((x) => x.trackId === f.id)
    return { f, names: server?.names ?? local.names, values: s ? s.values ?? null : local.values }
  })
  const names = read[0]?.names ?? []
  const misses = server?.misses ?? read.filter((x) => !x.values).length
  return (
    <>
      <PatternField kind="names" value={pattern} onChange={setPattern} menu={menu} setMenu={setMenu}
        example={null} />
      <CleanupRow value={cleanup} onChange={setCleanup} />
      {misses > 0 && <ul className="tag-notes"><li className="warn"><I.Warning size={16} />{misses === 1 ? 'Template cannot be applied to 1 file, it does not match' : `Template cannot be applied to ${misses} files, they do not match`}</li></ul>}
      <div className="tag-table-wrap">
        <table className="tag-table">
          <thead><tr>{names.map((n) => <th key={n} className={keyOf(n) === 'date' ? 'short date' : shortTags.has(keyOf(n)) ? 'short' : ''}>{tagName(keyOf(n))}</th>)}</tr></thead>
          <tbody>
            {read.map(({ f, values }) => (
              <tr key={fileKey(f)}>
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


/** Tags that hold a number or a key: their column is narrow, the names get the room. */
const shortTags = new Set(['track', 'tracktotal', 'disc', 'disctotal', 'date', 'bpm', 'initialkey'])

const tabs: [TagTab, string][] = [['tags', 'Tags'], ['rename', 'Tag to filename'], ['names', 'Filename to tag'], ['cover', 'Cover']]

function confirmLabel(tab: TagTab, n: number) {
  if (tab === 'rename') return n ? `Rename ${plural(n, 'file')}` : 'Rename'
  if (tab === 'cover') return 'Save cover'
  return 'Save'
}

/** What the Tags tab changes in each file: shared fields for every file, a row's fields for its own. */
function tagChanges(files: TagFile[], edits: Edits, added: NewTag[]): TrackChanges[] {
  return files.map((f) => {
    const tags: Record<string, string | null> = {}
    for (const [id, value] of Object.entries(edits)) {
      const bar = id.lastIndexOf('|')
      const [path, key] = bar < 0 ? [null, id] : [id.slice(0, bar), id.slice(bar + 1)]
      if (path !== null && path !== fileKey(f)) continue
      if (value !== (f.tags[key] ?? '')) tags[key] = value.trim() === '' ? null : value
    }
    for (const n of added) {
      const name = n.name.trim().toLowerCase()
      if (name && n.value !== (f.tags[name] ?? '')) tags[name] = n.value === '' ? null : n.value
    }
    return { trackId: f.id!, tags, stamp: f.stamp }
  }).filter((c) => Object.keys(c.tags).length > 0)
}

/** "Saving · 38 of 200" with its bar. */
function SavingLine({ s }: { s: Saving }) {
  const text = savingText(s)
  return (
    <span className="te-progress" role="status">
      {text}
      <span className="bar" role="progressbar" aria-label={text} aria-valuenow={Math.round((s.done / Math.max(1, s.total)) * 100)}>
        <span style={{ width: `${(s.done / Math.max(1, s.total)) * 100}%` }} />
      </span>
    </span>
  )
}

/** The editor: one dialog, the four jobs as tabs. */
function TagDialog({ r, close }: { r: TagEditorRequest; close: () => void }) {
  const [tab, setTab] = useState<TagTab>(r.tab ?? 'tags')
  const [edits, setEdits] = useState<Edits>(r.edits ?? {})
  const [added, setAdded] = useState<NewTag[]>([])
  const [cover, setCover] = useState<CoverChange>()
  const [saveTo, setSaveTo] = useState<Target>(r.saveTo ?? 'files')
  const [busy, setBusy] = useState(false)
  // Shown only for a save that takes a moment
  const saving = useAtomValue(savingAtom)
  const slow = useDelayed(busy && !!saving)
  const over = useCoverDrop((c) => { setCover(c); setTab('cover') })
  const files = r.files
  const [pattern, setPattern] = useState(() => r.pattern ?? bestRename(r.files))
  const [namesPattern, setNamesPattern] = useState(() => r.pattern ?? bestPattern(r.files))
  const [cleanup, setCleanup] = useState(noCleanup)
  // The templates menu, one for both template tabs: Esc closes it first, and a tab change too
  const [menu, setMenu] = useState(!!r.patternsOpen)
  // The question before closing with changes, and the field to go back to after "Keep editing"
  const [asking, setAsking] = useState<Element | null>(null)
  const [first] = useState(() => ({ pattern, namesPattern }))
  const ids = files.map((f) => f.id!).filter(Boolean)
  // Rename and Filename to tag go by the server's previews: Save waits for the one of what is typed now
  const renamePreview = usePreview(tab === 'rename', `${ids.join()}|${pattern}`, () => previewRename(ids, pattern))
  const namesPreview = usePreview(tab === 'names', `${ids.join()}|${namesPattern}|${JSON.stringify(cleanup)}`,
    () => previewNames(ids, namesPattern, cleanup.swaps, cleanup.case))
  const count = renamePreview ? renames(pattern, files, renamePreview).count : 0
  const tagSave = tagChanges(files, edits, added)
  const namesSave: TrackChanges[] = (namesPreview?.files ?? []).filter((x) => Object.keys(x.changes).length > 0)
    .map((x) => ({ trackId: x.trackId, tags: x.changes, stamp: files.find((f) => f.id === x.trackId)?.stamp }))
  const artist = new Set(files.map((f) => f.tags.album_artist || f.tags.artist || ''))
  // Folder is offered for a cover only, when the folder holds this one album
  const to = saveTo === 'folder' && (tab !== 'cover' || !r.folderCover) ? 'files' : saveTo

  /** Files that could not be saved open the "not saved" dialog, each with Save in Coral. */
  const after = (result: SaveResult, kind: 'tags' | 'rename' | 'cover', inCoral?: (ids: string[]) => Promise<SaveResult>) => {
    savedToast(result, kind)
    const failed = notSaved(result)
    if (failed.length) {
      showNotSaved({
        results: failed, saved: result.saved,
        saveInCoral: async (only) => { if (inCoral) savedToast(await inCoral(only), kind) },
      })
    }
  }

  // What the user typed or picked: closing the dialog then asks first
  const changed = tagSave.length > 0 || added.some((n) => n.name.trim() || n.value) || cover !== undefined
    || pattern !== first.pattern || namesPattern !== first.namesPattern || JSON.stringify(cleanup) !== JSON.stringify(noCleanup)
  // What another tab holds while this tab's save runs: typed tags, a picked cover
  const tagsLeft = tab !== 'tags' && (tagSave.length > 0 || added.some((n) => n.name.trim() || n.value))
  const coverLeft = tab !== 'cover' && cover !== undefined
  const dismiss = () => {
    if (menu) setMenu(false)
    // A save that runs goes on, and its progress moves to a notice; what another tab holds asks first
    else if (busy && !tagsLeft && !coverLeft) close()
    else if (changed) setAsking(document.activeElement ?? document.body)
    else close()
  }

  const confirm = async () => {
    setBusy(true)
    try {
      if (tab === 'tags' || tab === 'names') {
        const changes = tab === 'tags' ? tagSave : namesSave
        const result = await withProgress('Tags', changes.length, () => saveTags(changes, to === 'coral' ? 'coral' : 'files'))
        if (tab === 'names') void rememberNameTemplate(namesPattern)
        after(result, 'tags', (only) => saveTags(changes.filter((c) => only.includes(c.trackId)), 'coral', false))
      } else if (tab === 'rename') {
        after(await withProgress('Rename', count, () => renameFiles(ids, pattern)), 'rename')
      } else if (cover !== undefined) {
        const picture = cover ? await (await fetch(cover.url)).blob() : null
        after(await withProgress('Cover', ids.length, () => saveCover(ids, picture, to)), 'cover', () => saveCover(ids, picture, 'coral'))
      }
      // Typed tags or a picked cover on another tab stay: the editor stays open with the files as they are now
      if (!tagsLeft && !coverLeft) return close()
      if (getDefaultStore().get(tagEditorAtom) !== r) return
      if (tab === 'cover') setCover(undefined)
      if (tab === 'tags') { setEdits({}); setAdded([]) }
      openTagEditor({ ...r, files: await readTags(ids) })
      setTab(tagsLeft ? 'tags' : 'cover')
    } catch (e) {
      showToast({ text: e instanceof Error ? e.message : 'Coral could not save the changes.' })
    } finally {
      setBusy(false)
    }
  }

  return (
    <>
      <Dialog step="Edit tags" title={r.title} onCancel={dismiss} onConfirm={() => void confirm()} confirm={confirmLabel(tab, count)} className={`tag-editor${files.length > 1 ? ' many' : ''}`}
        confirmDisabled={busy || (tab === 'tags' && !tagSave.length) || (tab === 'cover' && cover === undefined) || (tab === 'rename' && !count) || (tab === 'names' && !namesSave.length)}
        aside={saving && slow ? <SavingLine s={saving} /> : tab !== 'rename' && <SaveTo value={to} onChange={setSaveTo} folder={tab === 'cover' && r.folderCover} />}>
        <p className="te-sub ell">{[artist.size === 1 ? [...artist][0] : null, plural(files.length, 'file')].filter(Boolean).join(' · ')}</p>
        <button type="button" className="te-cover" aria-label="Cover" onClick={() => setTab('cover')}>
          {cover ? <img src={cover.url} alt="" className="te-cover-art" /> : <Cover artwork={cover === null ? null : r.artwork} alt="" size="small" className="te-cover-art" />}
        </button>
        {over && tab !== 'cover' && <div className="te-drop"><I.Pencil size={22} />Drop it to make it the cover</div>}
        <div className="segmented tag-tabs" role="group" aria-label="Edit">
          {tabs.map(([t, label]) => <button key={t} type="button" aria-pressed={tab === t} onClick={() => { setTab(t); setMenu(false) }}>{label}</button>)}
        </div>
        <div className="tag-body">
          {/* Always there, unseen on the other tabs: the dialog keeps the size its tags need, so the buttons never move. */}
          <div className="te-pane" inert={tab !== 'tags'} data-hidden={tab !== 'tags' || undefined}>
            <TagsPane files={files} edits={edits} set={(k, v) => setEdits({ ...edits, [k]: v })} added={added} setAdded={setAdded} />
          </div>
          {tab !== 'tags' && (
            <div className="te-pane">
              {tab === 'rename' && <RenamePane files={files} pattern={pattern} setPattern={setPattern} menu={menu} setMenu={setMenu} server={renamePreview} />}
              {tab === 'names' && <NamesPane files={files} pattern={namesPattern} setPattern={setNamesPattern} menu={menu} setMenu={setMenu} cleanup={cleanup} setCleanup={setCleanup} server={namesPreview} />}
              {tab === 'cover' && <CoverPicker artwork={r.artwork} change={cover} set={setCover} over={over} />}
            </div>
          )}
        </div>
      </Dialog>
      {/* Outside the editor in React's tree: its Esc must not reach the editor's own */}
      {asking && <Dialog title="Discard your changes?" confirm="Discard" destructive cancelLabel="Keep editing" onConfirm={close} onCancel={() => { const field = asking as HTMLElement; setAsking(null); setTimeout(() => field.focus?.()) }} />}
    </>
  )
}

/**
 * After saving, when some files can't be saved (read-only, a format Coral can't write, a drive that is gone): each
 * with its reason and "Save in Coral". A file that is playing or in use isn't mentioned anywhere: it counts as saved,
 * and Coral writes it by itself as soon as it is free.
 */
function Failed() {
  const [n, setN] = useAtom(notSavedAtom)
  const [done, setDone] = useState<string[]>([])
  if (!n) return null
  const close = () => { setN(null); setDone([]) }
  const stuck = n.results.filter((f) => !done.includes(f.trackId))
  return (
    <Dialog title={`${plural(n.results.length, 'file')} not saved`} onCancel={close} onConfirm={close} confirm="Done" single="confirm" className="files">
      {n.saved > 0 && <p className="dlg-body">{plural(n.saved, 'file')} saved.</p>}
      <ul className="dlg-files tag-failed">
        {stuck.map((f) => (
          <li key={f.trackId}>
            <span className="tag-failed-t">
              <span className="head"><span className="ell">{f.fileName}</span></span>
              <span className="does">{f.reason}</span>
            </span>
            {f.canSaveInCoral && <button type="button" className="pill small" onClick={() => void n.saveInCoral([f.trackId]).then(() => setDone([...done, f.trackId]))}>Save in Coral</button>}
          </li>
        ))}
      </ul>
    </Dialog>
  )
}

/** The editor and the "not saved" dialog, over any page. */
export function TagEditor() {
  const [r, setR] = useAtom(tagEditorAtom)
  const [coverTo, setCoverTo] = useState<Target>('files')
  // A save that runs with the editor closed: its progress in a notice, until the saved notice takes its place
  const saving = useAtomValue(savingAtom)
  useEffect(() => {
    if (saving && !r) showToast({ text: savingText(saving), sticky: true, tag: 'tag-saving', progress: saving.done / Math.max(1, saving.total) })
    else if (!saving) dismissToast('tag-saving')
  }, [saving, r])
  return (
    <>
      {/* A save that ends after the editor closed must not close another one opened meanwhile */}
      {r ? <TagDialog key={r.files.map((f) => f.id).join()} r={r} close={() => setR((cur) => (cur === r ? null : cur))} />
        : <CoverDialog saveTo={(folder) => <SaveTo value={coverTo} onChange={setCoverTo} folder={folder} />} saveToValue={coverTo} />}
      <Failed />
    </>
  )
}

