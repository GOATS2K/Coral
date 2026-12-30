import { useAtom, useAtomValue } from 'jotai'
import { Fragment, useEffect, useState } from 'react'
import { andList, plural } from '../lib/format'
import { Cover } from './Cover'
import { CoverDialog, openEditorCover } from './CoverEditor'
import { Dialog } from './Dialog'
import { FolderHeading, moveLine } from './NameFolders'
import * as I from './icons'
import { notSavedAtom, openTagEditor, showNotSaved, tagEditorAtom, tagEditorIsOpen, type TagEditorRequest } from '../state/tagEditor'
import { useDelayed } from '../lib/hooks'
import { isMac } from '../state/quickSearch'
import { checkNames, errorText, notSaved, savingAtom, savingText, withProgress, type NameCheck, type NewName, type Saving, readCredits, readTags, renameFiles, rememberNameTemplate, savedToast, saveTags, withFreshStamps, type SaveResult, type SaveTo as Target, type TrackChanges } from '../lib/tagEditing'
import { dismissToast, showToast } from '../state/toast'
import { noCleanup, swapText, type Case, type Cleanup, type Swap } from './tagCleanup'
import { artistCredits, baseName, bestPattern, bestRename, formatName, hasFolder, keyOf, patterns, readPattern, stem, templateError, titleCredits, type Credit, type TagFile } from './tagPattern'

/*
 * The tag editor (admins): one dialog, drawn from the files openTagEditor gets from the server. Every
 * save goes to the server, which writes the files safely or keeps the change only in Coral.
 */

/** Every tag a scan stores: each always has its place, also when it is empty. Any other tag shows its own name. */
const known: [string, string][] = [
  ['title', 'Title'], ['artist', 'Artist'], ['album', 'Album'], ['album_artist', 'Album artist'], ['date', 'Year'],
  ['genre', 'Genre'], ['label', 'Label'], ['catalognumber', 'Catalogue number'], ['track', 'Track number'], ['tracktotal', 'Total tracks'],
  ['disc', 'Disc number'], ['disctotal', 'Total discs'], ['initialkey', 'Key'], ['bpm', 'BPM'], ['isrc', 'ISRC'], ['upc', 'UPC'], ['compilation', 'Compilation'], ['comment', 'Comment'],
]
/** An M4A's own tags come as "----:com.example:mood": the last part is the name. */
const shortName = (key: string) => (key.startsWith('----:') ? key.slice(key.lastIndexOf(':') + 1) : key)
const tagName = (key: string) => known.find(([k]) => k === key)?.[1] ?? shortName(key).toUpperCase()

/** Tags other apps keep for themselves: DJ software's markers, or values that aren't text. */
const appDataPrefixes = ['serato_', '----:com.serato.', 'traktor', 'rekordbox', 'engine_']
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
function Field({ k, files, edits, set, of, quiet, end }: {
  k: string; files: TagFile[]; edits: Edits; set: (key: string, value: string) => void; of?: TagFile; quiet?: boolean; end?: React.ReactNode
}) {
  const id = of ? `${fileKey(of)}|${k}` : k
  const values = new Set((of ? [of] : files).map((f) => f.tags[k] ?? ''))
  const was = values.size === 1 ? [...values][0] : null
  // Filenames may give each file its own value of a shared field
  const now = new Set((of ? [of] : files).map((f) => edits[`${fileKey(f)}|${k}`] ?? f.tags[k] ?? ''))
  const shown = edits[id] ?? (now.size === 1 ? [...now][0] : null)
  const changed = shown !== was || (shown === null && files.some((f) => (edits[`${fileKey(f)}|${k}`] ?? f.tags[k] ?? '') !== (f.tags[k] ?? '')))
  const name = tagName(k)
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
      {!quiet && <span className="te-name ell" title={k.startsWith('----:') ? k : undefined}>{name}{several > 1 && <> · {several} values</>}</span>}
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
type NewTag = { name: string; value: string }

/** Ctrl+Down and Ctrl+Up (⌘ on macOS, which keeps Ctrl+Down for itself) in the track table: the same column of the next or previous track, its text selected as Tab does. */
function moveRow(e: React.KeyboardEvent) {
  if (!(isMac ? e.metaKey : e.ctrlKey) || (e.key !== 'ArrowDown' && e.key !== 'ArrowUp')) return
  const row = (e.target as Element).closest('.te-tr')
  if (!row) return
  e.preventDefault()
  const to = e.key === 'ArrowDown' ? row.nextElementSibling : row.previousElementSibling
  const field = to?.querySelectorAll('input')[[...row.querySelectorAll('input')].indexOf(e.target)]
  field?.focus()
  field?.select()
}

function TagsPane({ files, edits, set, added, setAdded, fill }: {
  files: TagFile[]; edits: Edits; set: (key: string, value: string) => void; added: NewTag[]; setAdded: (a: NewTag[]) => void
  /** Fill from filename is open: each row shows its filename, as find and replace leave it */
  fill: (Fill & { pattern: string }) | null
}) {
  const single = files.length === 1
  const field = (k: string) => <Field key={k} k={k} files={files} edits={edits} set={set} />
  // Also a tag only the filenames give ({mix})
  const extra = Object.keys(edits).map((id) => id.slice(id.lastIndexOf('|') + 1)).filter((k) => !files.some((f) => k in f.tags))
  const names = [...new Set([...rows(files).map((x) => x.key), ...extra])].filter((k) => !known.some(([n]) => n === k))
  const data = names.filter((k) => files.some((f) => isData(f.tags[k])))
  const long = (k: string) => files.some((f) => isLong(f.tags[k] ?? null))
  // Short ones first: long text has a line of its own
  const others = names.filter((k) => !data.includes(k)).sort((a, b) => Number(long(a)) - Number(long(b)))
  const appData = [...new Set([...data.map(tagName), ...files.flatMap((f) => (f.appData ?? []).map((a) => a.name))])]
  const shared = (
    <div key="shared" className={`te-grid${single ? ' single' : ''}`}>
      {single && <>{field('title')}<Field k="artist" files={files} edits={edits} set={set} end={<Roles f={files[0]} edits={edits} single />} /></>}
      {field('album')}{field('album_artist')}
      {field('date')}{field('genre')}{field('label')}{field('catalognumber')}
      {single && field('track')}{field('tracktotal')}{field('disc')}{field('disctotal')}
      {single && <>{field('initialkey')}{field('bpm')}{field('isrc')}</>}
      {field('upc')}
      <Compilation files={files} edits={edits} set={set} />
      {field('comment')}
    </div>
  )
  const tracks = !single && (
    <section key="tracks" className="te-tracks" aria-label="Tracks" onKeyDown={moveRow}>
      <div className="te-tr te-th" aria-hidden="true"><span>#</span><span>Title</span><span>Artist</span><span>Key</span><span>BPM</span><span>ISRC</span></div>
      {files.map((f) => (
        <div className="te-tr" key={fileKey(f)}>
          <Field k="track" of={f} files={files} edits={edits} set={set} quiet />
          <Field k="title" of={f} files={files} edits={edits} set={set} quiet />
          <Field k="artist" of={f} files={files} edits={edits} set={set} quiet end={<Roles f={f} edits={edits} single={false} />} />
          {['initialkey', 'bpm', 'isrc'].map((k) => <Field key={k} k={k} of={f} files={files} edits={edits} set={set} quiet />)}
          {fill && <FileName f={f} fill={fill} />}
        </div>
      ))}
      <p className="te-keys">{isMac ? '⌘↑ and ⌘↓' : 'Ctrl ↑ and Ctrl ↓'} move between tracks</p>
    </section>
  )
  return (
    <>
      {/* While filenames fill the tags, the tracks they fill come first */}
      {fill ? [tracks, shared] : [shared, tracks]}
      <section className="te-others" aria-label="Other tags">
        {(others.length > 0 || added.length > 0) && <h3>Other tags</h3>}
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
        </div>
        <button type="button" className="te-add" onClick={() => setAdded([...added, { name: '', value: '' }])}><I.Plus size={16} />Add tag</button>
        {/* Closed until asked for: nothing here can be edited, and a save keeps it byte for byte */}
        {appData.length > 0 && (
          <details className="te-appdata">
            <summary><I.ChevronDown size={16} />Data from other apps</summary>
            <p>{appData.join(', ')}</p>
          </details>
        )}
      </section>
    </>
  )
}

/** Where tag changes go. Shown left of the dialog's buttons. */
function SaveTo({ value, onChange, folder }: { value: Target; onChange: (v: Target) => void; folder?: boolean }) {
  return (
    <span className="tag-saveto">
      <span id="saveto-label">Save to</span>
      <span className="segmented" role="radiogroup" aria-labelledby="saveto-label">
        <button type="button" role="radio" aria-checked={value === 'files'} aria-pressed={value === 'files'} onClick={() => onChange('files')}>Files</button>
        {folder && <button type="button" role="radio" aria-checked={value === 'folder'} aria-pressed={value === 'folder'} onClick={() => onChange('folder')}>Folder</button>}
        <button type="button" role="radio" aria-checked={value === 'coral'} aria-pressed={value === 'coral'} onClick={() => onChange('coral')}>Only Coral</button>
      </span>
    </span>
  )
}

/** The template field with its templates menu (recent and ready-made). */
function PatternField({ value, onChange, menu, setMenu, folders }: {
  folders?: boolean
  value: string; onChange: (v: string) => void; menu: boolean; setMenu: (open: boolean) => void
}) {
  const recent = patterns.recent.filter((p) => folders || !hasFolder(p))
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
          {recent.length > 0 && (
            <>
              <div className="hdr">Recent</div>
              {recent.map((p) => <button key={p} type="button" role="menuitem" onClick={() => pick(p)}><span className="label">{p}</span></button>)}
              <div className="sep" />
              <div className="hdr">Ready-made</div>
            </>
          )}
          {[...patterns.ready, ...(folders ? patterns.folders : [])].map(([label, p]) => (
            <button key={p} type="button" role="menuitem" onClick={() => pick(p)} className="two">
              <span className="label">{label}</span><span className="tag-p ell">{p}</span>
            </button>
          ))}
        </div>
      )}
    </div>
  )
}

/** Reading tags out of filenames, as the user set it up. The template is Coral's own pick until they type or pick one. */
type Fill = { pattern: string | null; cleanup: Cleanup }
const patternOf = (files: TagFile[], fill: Fill) => fill.pattern ?? bestPattern(files, fill.cleanup)
/** The template once it fits a file: it goes into the user's recent ones. */
const usedPattern = (files: TagFile[], fill: Fill) => {
  const pattern = patternOf(files, fill)
  return files.some((f) => readPattern(pattern, f, fill.cleanup).values) ? pattern : null
}

/** What the filenames give, as edits: a value all files share goes in the shared field. */
function filled(files: TagFile[], fill: Fill): Edits {
  const pattern = patternOf(files, fill)
  const read = files.map((f) => ({ f, ...readPattern(pattern, f, fill.cleanup) }))
  const out: Edits = {}
  read[0]?.names.map(keyOf).forEach((key, i) => {
    const values = read.map((x) => x.values?.[i] ?? undefined)
    const shared = !rowTags.has(key) && values.every((v) => v !== undefined && v === values[0])
    if (files.length === 1 || shared) {
      if (values[0] !== undefined && !sameNumber(values[0], files[0].tags[key])) out[key] = values[0]
    } else read.forEach(({ f }, j) => { if (values[j] !== undefined && !sameNumber(values[j], f.tags[key])) out[`${fileKey(f)}|${key}`] = values[j] })
  })
  return out
}

/** Tags with a field in each track's row. */
const rowTags = new Set(['track', 'title', 'artist', 'initialkey', 'bpm', 'isrc'])

/** 01 and 1 are the same number. */
const sameNumber = (a: string, b = '') => /^\d+$/.test(a) && /^\d+$/.test(b) && Number(a) === Number(b)

/** A track's filename after find and replace, and whether the template fits it. */
function FileName({ f, fill }: { f: TagFile; fill: Fill & { pattern: string } }) {
  const fits = !!readPattern(fill.pattern, f, fill.cleanup).values
  return <span className="te-file"><span className="ell">{swapText(stem(f.path), fill.cleanup.swaps)}</span>{!fits && <span className="tag-nofit">No match</span>}</span>
}

const cases: [Case, string][] = [['keep', 'As is'], ['title', 'Title Case'], ['sentence', 'Sentence case'], ['lower', 'lower'], ['upper', 'UPPER']]

/** Find and replace on the filename, as many as needed. */
function Swaps({ value, onChange }: { value: Cleanup; onChange: (c: Cleanup) => void }) {
  const { swaps } = value
  const set = (i: number, change: Partial<Swap>) => onChange({ ...value, swaps: swaps.map((s, j) => (j === i ? { ...s, ...change } : s)) })
  return (
    <div className="te-swaps">
      <span className="te-name">Find in filename</span><span className="te-name">Replace with</span><span />
      {swaps.map((s, i) => (
        <Fragment key={i}>
          <SpaceField label="Find in filename" value={s.find} onChange={(find) => set(i, { find })} />
          <SpaceField label="Replace with" value={s.replace} placeholder={s.find ? 'Nothing' : ''} onChange={(replace) => set(i, { replace })} />
          {i === swaps.length - 1
            ? <button type="button" className="icon-btn" aria-label="Add another" disabled={!s.find} onClick={() => onChange({ ...value, swaps: [...swaps, { find: '', replace: '' }] })}><I.Plus size={16} /></button>
            : <button type="button" className="icon-btn" aria-label="Remove" onClick={() => onChange({ ...value, swaps: swaps.filter((_, j) => j !== i) })}><I.Close size={16} /></button>}
        </Fragment>
      ))}
    </div>
  )
}

/** A text field that names a space, which would look empty. */
function SpaceField({ label, value, placeholder, onChange }: { label: string; value: string; placeholder?: string; onChange: (v: string) => void }) {
  return (
    <span className="te-space">
      <input className="te-in" data-no-focus="" aria-label={label} value={value} spellCheck={false} placeholder={placeholder} onChange={(e) => onChange(e.target.value)} />
      {/^ +$/.test(value) && <span aria-hidden="true">Space</span>}
    </span>
  )
}

/** Fill from filename, over the tags it fills: clean up the name, see what is left, then the template that reads it. */
function FillPane({ files, fill, setFill, menu, setMenu, onUndo, onDone }: {
  files: TagFile[]; fill: Fill; setFill: (f: Fill) => void; menu: boolean; setMenu: (open: boolean) => void; onUndo: () => void; onDone: () => void
}) {
  const pattern = patternOf(files, fill)
  const misses = files.filter((f) => !readPattern(pattern, f, fill.cleanup).values).length
  const name = stem(files[0].path)
  return (
    <section className="te-fill" aria-label="Fill from filename">
      {files.length === 1 && <p className="te-from"><span className="te-name">Filename</span><span>{name}</span></p>}
      <Swaps value={fill.cleanup} onChange={(cleanup) => setFill({ ...fill, cleanup })} />
      {files.length === 1 && <p className="te-from"><span className="te-name">Becomes</span><span>{swapText(name, fill.cleanup.swaps)}</span></p>}
      <PatternField value={pattern} onChange={(p) => setFill({ ...fill, pattern: p })} menu={menu} setMenu={setMenu} />
      <div className="te-fill-end">
        <div className="te-case">
          <span className="te-name" id="te-case">Case</span>
          <span className="segmented" role="radiogroup" aria-labelledby="te-case">
            {cases.map(([c, label]) => <button key={c} type="button" role="radio" aria-checked={fill.cleanup.case === c} aria-pressed={fill.cleanup.case === c} onClick={() => setFill({ ...fill, cleanup: { ...fill.cleanup, case: c } })}>{label}</button>)}
          </span>
        </div>
        <span className="te-fill-buttons">
          <button type="button" className="pill small" onClick={onUndo}>Undo fill</button>
          <button type="button" className="pill small" onClick={onDone}>Done</button>
        </span>
      </div>
      {misses > 0 && <ul className="tag-notes"><li className="warn"><I.Warning size={16} />{files.length === 1 ? 'The template does not match this filename' : `The template does not match ${plural(misses, 'file')}`}</li></ul>}
    </section>
  )
}

const nameProblem = {
  Taken: (name: string) => `Another file is named ${name}`,
  Reserved: (name: string, folder: string | null) => `Windows cannot use the name ${folder === null ? '' : `${folder}/`}${name}`,
  TooLong: () => 'The new name is too long',
  Unreachable: () => 'Coral cannot reach the new folder',
}

/** "Album artist and title are empty" */
function emptyLine(keys: string[]) {
  const text = andList(keys.map((k) => tagName(k).toLowerCase()))
  return `${text[0].toUpperCase()}${text.slice(1)} ${keys.length === 1 ? 'is' : 'are'} empty`
}

/** The file's folder in its music folder; empty: the music folder itself */
const folderNow = (f: TagFile) => f.path.slice(0, Math.max(0, f.path.length - baseName(f.path).length - 1))

/** Every file's new name from its saved tags, why a file keeps its name, and what is wrong with the template. */
function newNames(template: string, files: TagFile[], check?: NameCheck) {
  // A template that is wrong gives no names: "{}" would name an empty tag
  const wrong = templateError(template)
  if (wrong) return { list: [], stuck: false, error: wrong, names: [], count: 0 }
  const list = files.map((f) => {
    const { folder: asked, stem, name, empty } = formatName(template, f)
    const from = folderNow(f)
    const now = baseName(f.path)
    const problem = check?.problems[fileKey(f)]
    // A Mac's HFS+ drive spells "é" as "e" and an accent: that is the same name
    const differs = name.normalize('NFC') !== now.normalize('NFC')
    // As the disk spells it already, once the server said so
    const to = asked === null ? from : check?.folders[asked] ?? asked
    const moves = to.normalize('NFC').toLowerCase() !== from.normalize('NFC').toLowerCase()
    const keeps = empty.length ? emptyLine(empty) : (differs || moves) && problem ? nameProblem[problem](name, asked) : null
    return { f, now, stem, name, differs, empty, keeps, asked, folder: keeps ? from : to, moves: !keeps && moves, changes: !keeps && (differs || moves) }
  })
  // Two files never get one name: Windows and macOS ignore case. Two tracks with one path are one file, or in two music folders
  const targets = [...new Map(list.filter((x) => !x.keeps).map((x) => [x.f.path, `${x.folder}/${x.name}`.normalize('NFC').toLowerCase()])).values()]
  const stuck = list.every((x) => x.empty.length)
  const error = (list.some((x) => !x.empty.length && !x.stem) ? 'The template gives no file name.' : null)
    ?? (new Set(targets).size < targets.length ? 'Some files would get the same name.' : null)
  const names = error ? [] : list.filter((x) => x.changes).map((x): NewName => ({ trackId: x.f.id!, fileName: x.name, ...(x.moves && { folder: x.asked }) }))
  return { list, stuck, error, names, count: names.length }
}

/** The server's check of the names, a moment after the last key; ready once it is about these names. */
function useNameCheck(names: NewName[]) {
  const asked = JSON.stringify(names)
  const [last, setLast] = useState<{ asked: string; check: NameCheck } | null>(null)
  useEffect(() => {
    const tracks = JSON.parse(asked) as NewName[]
    if (!tracks.length) return
    let stale = false
    const wait = setTimeout(() => {
      checkNames(tracks).then((check) => { if (!stale) setLast({ asked, check }) },
        (e: unknown) => { if (!stale) showToast({ text: errorText(e, 'Coral could not rename the files.') }) })
    }, 250)
    return () => { stale = true; clearTimeout(wait) }
  }, [asked])
  const ready = last?.asked === asked
  // While the user types, the line about the move and the spelling of the folders stay
  return { ready, check: last ? { ...last.check, problems: ready ? last.check.problems : {} } : undefined }
}

/** Tag to filename: the template, and under it every new name before anything changes. */
function RenamePane({ files, template, setTemplate, menu, setMenu, check, unsaved }: {
  files: TagFile[]; template: string; setTemplate: (t: string) => void; menu: boolean; setMenu: (open: boolean) => void; check?: NameCheck
  /** The editor holds typed values: the names don't have them yet */
  unsaved: boolean
}) {
  const { list, stuck, error, count } = newNames(template, files, check)
  const moving = error ? [] : list.filter((x) => x.moves)
  const folders = [...new Set(list.map((x) => (moving.length ? x.folder : '')))]
  const problem = error ?? (stuck ? `${emptyLine([...new Set(list.flatMap((x) => x.empty))])}. Fill in the tag first, or change the template.` : null)
  return (
    <>
      <section className="te-fill" aria-label="Tag to filename">
        <PatternField folders value={template} onChange={setTemplate} menu={menu} setMenu={setMenu} />
        {(problem || unsaved || count > 0) && (
          <ul className="tag-notes">
            {problem && <li className="error" role="alert"><I.Warning size={16} />{problem}</li>}
            {unsaved && <li className="warn"><I.Warning size={16} />Your changes are not saved. New names use the saved tags.</li>}
            {moving.length > 0 && <li>{moveLine(moving.length, new Set(moving.map((x) => x.folder)).size, check?.oldFolders ?? 0)}</li>}
          </ul>
        )}
      </section>
      {!error && (
        <ul className="te-names" aria-label="New names">
          {folders.map((folder) => (
            <Fragment key={folder}>
              {moving.length > 0 && <FolderHeading folder={folder} />}
              {list.filter((x) => !moving.length || x.folder === folder).map((x) => (
                <li key={fileKey(x.f)} className={x.changes ? '' : 'same'}>
                  <span className="new">{x.keeps ? x.now : x.name}</span>
                  <span className={x.keeps && !stuck ? 'from needs' : 'from'}>{stuck ? 'Keeps its name' : x.keeps ?? (x.differs ? `Now ${x.now}` : 'Same name')}</span>
                </li>
              ))}
            </Fragment>
          ))}
        </ul>
      )}
    </>
  )
}

/** What changes in each file: shared fields for every file, a row's fields for its own. */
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

/** The editor. */
function TagDialog({ r, close, setFiles }: { r: TagEditorRequest; close: () => void; setFiles: (files: TagFile[]) => void }) {
  // What the user typed. While Fill from filename is open: from before it (typed), and since (over), with the filenames' values between
  const [typed, setTyped] = useState<Edits>(r.failed?.typed ?? {})
  const [over, setOver] = useState<Edits>({})
  const [fill, setFill] = useState<Fill | null>(null)
  const [used, setUsed] = useState<string | null>(null)
  // Tag to filename is open, with this template: it takes the place of the fields, which keep what was typed
  const [rename, setRename] = useState<string | null>(null)
  const [added, setAdded] = useState<NewTag[]>(r.failed?.added ?? [])
  const [saveTo, setSaveTo] = useState<Target>(r.saveTo ?? 'files')
  const [busy, setBusy] = useState(false)
  // Why the last save or rename failed: a toast would be behind the editor
  const [error, setError] = useState(r.failed?.error)
  // Shown only for a save that takes a moment
  const saving = useAtomValue(savingAtom)
  const slow = useDelayed(busy && !!saving)
  const files = r.files
  // The templates menu: Esc closes it first
  const [menu, setMenu] = useState(false)
  // The question before closing with changes, and the field to go back to after "Keep editing"
  const [asking, setAsking] = useState<Element | null>(null)
  const byName = fill ? filled(files, fill) : {}
  // A file's own value from its name goes before one typed for all files earlier
  const own = new Set(Object.keys(byName).filter((id) => id.includes('|')).map((id) => id.slice(id.lastIndexOf('|') + 1)))
  const edits: Edits = fill ? { ...Object.fromEntries(Object.entries(typed).filter(([id]) => !own.has(id))), ...byName, ...over } : typed
  const set = (k: string, v: string) => (fill ? setOver({ ...over, [k]: v }) : setTyped({ ...typed, [k]: v }))
  const endFill = (keep: boolean) => {
    if (keep && fill) setUsed(usedPattern(files, fill))
    setTyped(keep ? edits : { ...typed, ...over })
    setOver({})
    setFill(null)
    setMenu(false)
  }
  const tagSave = tagChanges(files, edits, added)
  const artist = new Set(files.map((f) => f.tags.album_artist || f.tags.artist || ''))

  /** Files that could not be saved open the "not saved" dialog, each with Save in Coral. */
  const after = (result: SaveResult, inCoral: (ids: string[]) => Promise<SaveResult>) => {
    savedToast(result)
    const failed = notSaved(result)
    if (failed.length) {
      showNotSaved({
        results: failed, saved: result.saved,
        saveInCoral: async (only) => savedToast(await inCoral(only)),
      })
    }
  }

  // What the user typed: closing the dialog then asks first
  const changed = tagSave.length > 0 || added.some((n) => n.name.trim() || n.value)
  const dismiss = () => {
    if (menu) setMenu(false)
    // A save that runs goes on, and its progress moves to a notice
    else if (busy) close()
    else if (changed) setAsking(document.activeElement ?? document.body)
    else close()
  }

  const { ready, check } = useNameCheck(rename === null ? [] : newNames(rename, files).names)
  const renames = rename === null ? [] : newNames(rename, files, check).names
  const showRename = (open: boolean) => {
    if (fill) endFill(true)
    setMenu(false)
    setError(undefined)
    setRename(open ? bestRename(files) : null)
  }

  /** The album's cover, over the editor: what is typed here stays. */
  const showCover = () => openEditorCover(r.albumId!, files[0].tags.album || r.title, r.artwork, files.length)

  const confirmRename = async (template: string) => {
    setBusy(true)
    setError(undefined)
    try {
      const result = await withProgress(renames.length, () => renameFiles(renames))
      void rememberNameTemplate(template)
      savedToast(result, 'names')
      const failed = notSaved(result)
      if (failed.length) showNotSaved({ results: failed, saved: result.saved, renamed: true })
      if (!changed) return close()
      // What was typed stays, ready for Save, over the files as they are now
      setFiles(await readTags(files.map((f) => f.id!)).catch(() => files))
      showRename(false)
    } catch (e) {
      setError(errorText(e, 'Coral could not rename the files.'))
    } finally {
      setBusy(false)
    }
  }

  const confirm = async () => {
    if (rename !== null) return confirmRename(rename)
    // The save goes on without the editor; a toast says when it is done
    close()
    try {
      const result = await withProgress(tagSave.length, async () => saveTo === 'coral' ? saveTags(tagSave, 'coral') : saveTags(await withFreshStamps(tagSave, files), 'files'))
      const pattern = fill ? usedPattern(files, fill) : used
      if (pattern) void rememberNameTemplate(pattern)
      after(result, (only) => saveTags(tagSave.filter((c) => only.includes(c.trackId)), 'coral', false))
    } catch (e) {
      const error = errorText(e, 'Coral could not save the changes.')
      // Never over an editor opened meanwhile
      if (tagEditorIsOpen()) showToast({ text: error })
      else openTagEditor({ ...r, saveTo, failed: { error, typed: edits, added } })
    }
  }

  return (
    <>
      <Dialog step="Edit tags" title={r.title} onCancel={dismiss} onBack={rename === null ? undefined : () => showRename(false)}
        onConfirm={() => void confirm()} confirm={rename === null ? 'Save' : renames.length ? `Rename ${plural(renames.length, 'file')}` : 'Rename'} className={`tag-editor${files.length > 1 ? ' many' : ''}`}
        confirmDisabled={busy || !(rename === null ? tagSave.length : ready && renames.length)}
        aside={saving && slow ? <SavingLine s={saving} /> : rename === null && <SaveTo value={saveTo} onChange={setSaveTo} />}>
        <p className="te-sub ell">{[artist.size === 1 ? [...artist][0] : null, plural(files.length, 'file')].filter(Boolean).join(' · ')}</p>
        {/* Files of several albums have no one cover to change */}
        {r.albumId
          ? <button type="button" className="te-cover" aria-label="Cover" onClick={() => void showCover()}><Cover artwork={r.artwork} alt="" size="small" className="te-cover-art" /></button>
          : <span className="te-cover"><Cover artwork={r.artwork} alt="" size="small" className="te-cover-art" /></span>}
        <div className="tag-tabs">
          <button type="button" className="pill small" aria-expanded={!!fill} onClick={() => { setRename(null); setMenu(false); if (fill) endFill(true); else setFill({ pattern: null, cleanup: noCleanup }) }}>Fill from filename</button>
          <button type="button" className="pill small" aria-expanded={rename !== null} onClick={() => showRename(rename === null)}>Tag to filename</button>
        </div>
        <div className="tag-body">
          <div className="te-pane">
            {fill && <FillPane files={files} fill={fill} setFill={setFill} menu={menu} setMenu={setMenu} onUndo={() => endFill(false)} onDone={() => endFill(true)} />}
            {rename === null
              ? <TagsPane files={files} edits={edits} set={set} added={added} setAdded={setAdded} fill={fill && { ...fill, pattern: patternOf(files, fill) }} />
              : <RenamePane files={files} template={rename} setTemplate={setRename} menu={menu} setMenu={setMenu} check={check} unsaved={changed} />}
          </div>
        </div>
        {error && <p className="dlg-note error" role="alert">{error}</p>}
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
  // Why "Save in Coral" failed, on that file's line: a toast would be behind this dialog
  const [errors, setErrors] = useState<Record<string, string>>({})
  if (!n) return null
  const close = () => { setN(null); setDone([]); setErrors({}) }
  const stuck = n.results.filter((f) => !done.includes(f.trackId))
  const saveInCoral = async (id: string) => {
    try {
      await n.saveInCoral?.([id])
      setDone((d) => [...d, id])
    } catch (e) {
      setErrors((x) => ({ ...x, [id]: errorText(e, 'Coral could not save the changes.') }))
    }
  }
  return (
    <Dialog title={`${plural(n.results.length, 'file')} not ${n.renamed ? 'renamed' : 'saved'}`} onCancel={close} onConfirm={close} confirm="Done" single="confirm" className="files">
      {n.saved > 0 && <p className="dlg-body">{plural(n.saved, 'file')} {n.renamed ? 'renamed' : 'saved'}.</p>}
      <ul className="dlg-files tag-failed">
        {stuck.map((f) => (
          <li key={f.trackId + f.fileName}>
            <span className="tag-failed-t">
              <span className="head"><span className="ell">{f.fileName}</span></span>
              <span className="does">{errors[f.trackId] ?? f.reason}</span>
            </span>
            {f.canSaveInCoral && <button type="button" className="pill small" onClick={() => void saveInCoral(f.trackId)}>Save in Coral</button>}
          </li>
        ))}
      </ul>
    </Dialog>
  )
}

/** The editor and the "not saved" dialog, over any page. */
export function TagEditor() {
  const [r, setR] = useAtom(tagEditorAtom)
  // A save that takes a moment with the editor closed: its progress in a notice, until the saved notice takes its place
  const saving = useAtomValue(savingAtom)
  const slow = useDelayed(!!saving && !r, 1000)
  useEffect(() => {
    if (saving && slow) showToast({ text: savingText(saving), sticky: true, tag: 'tag-saving', progress: saving.done / Math.max(1, saving.total) })
    else if (!saving) dismissToast('tag-saving')
  }, [saving, slow])
  return (
    <>
      {/* A save that ends after the editor closed must not close another one opened meanwhile */}
      {r && <TagDialog key={r.files.map((f) => f.id).join()} r={r} close={() => setR((cur) => (cur === r ? null : cur))}
        setFiles={(files) => setR((cur) => (cur === r ? { ...r, files } : cur))} />}
      {/* From the album page, or over the editor by a click on its cover */}
      <CoverDialog saveTo={(value, onChange, folder) => <SaveTo value={value} onChange={onChange} folder={folder} />} />
      <Failed />
    </>
  )
}

