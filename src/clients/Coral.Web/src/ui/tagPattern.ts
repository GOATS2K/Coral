import { applyCase, hasCase, noCleanup, swapText, type Cleanup } from './tagCleanup'

/*
 * Templates with curly braces, for Fill from filename and Tag to filename: {track} - {artist} - {title}. Any tag by its
 * name, and everything else is text. A "?" makes a tag optional, and the text after it belongs to it: {track? - } is
 * "01 - ", or nothing without a track number. Coral.Desktop's TagTemplate reads names the same way: both are tested on
 * tests/Content/tagging/templates.json.
 */

/** A tag in a template: its name, and with a "?" the text that goes with it. */
const tagInBraces = /\{([^{}?]*)(?:\?([^{}]*))?\}/g
const escaped = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')

/**
 * One file: its place in the music folder ("2020 - Album/01 - Title.flac") and its tags by Coral's key. From the
 * server also: its track, its state when read (stamp) and other apps' data.
 */
export type TagFile = {
  path: string
  tags: Record<string, string>
  id?: string
  stamp?: string
  appData?: { name: string; size: number }[]
  /** Tags the file stores more than one value for (several fields, or two names): key → how many. */
  counts?: Record<string, number>
}

/** Names people use for the fields a file stores under another key. */
const aliases: Record<string, string> = { albumartist: 'album_artist', year: 'date', tracknumber: 'track', discnumber: 'disc', key: 'initialkey' }

export const baseName = (p: string) => p.slice(p.search(/[\\/][^\\/]*$/) + 1)
export const stem = (p: string) => baseName(p).replace(/\.[^.]+$/, '')

/**
 * Tags from a file name: the pattern's {tags} are the parts between its text. Values are null when the name doesn't fit,
 * and one value is null when the name has no such part ({track? - }).
 */
export function readPattern(pattern: string, f: TagFile, cleanup: Cleanup = noCleanup): { names: string[]; values: (string | null)[] | null } {
  const names: string[] = []
  let rx = ''
  let at = 0
  for (const m of pattern.matchAll(tagInBraces)) {
    if (!m[1]) continue
    names.push(m[1].toUpperCase())
    rx += escaped(pattern.slice(at, m.index)) + (m[2] === undefined ? '(.+?)' : `(?:(.+?)${escaped(m[2])})?`)
    at = m.index + m[0].length
  }
  const m = new RegExp(`^${rx}${escaped(pattern.slice(at))}$`).exec(swapText(stem(f.path), cleanup.swaps))
  const value = (v: string | undefined, name: string) => (v === undefined ? null
    : keepDate(f, name, withoutZeros(name, hasCase(keyOf(name)) ? applyCase(v.trim(), cleanup.case) : v.trim())))
  return { names, values: m ? names.map((name, i) => value(m[i + 1], name)) : null }
}

/** A tag's value in a file name: a track number has two digits, a year is the four digits of the date. */
function nameValue(f: TagFile, name: string) {
  const v = f.tags[keyOf(name)] ?? ''
  if (keyOf(name) === 'track') return v.split('/')[0].trim().replace(/^\d$/, '0$&')
  if (keyOf(name) === 'disc') return v.split('/')[0].trim()
  return name.toLowerCase() === 'year' ? /\d{4}/.exec(v)?.[0] ?? '' : v.trim()
}

/** What a file name can't hold on Windows, macOS or Linux. Each becomes "-". */
// eslint-disable-next-line no-control-regex
const badChars = /[\\/:*?"<>|\u0000-\u001f]/g

const clean = (name: string) => name.replace(badChars, '-').trim().replace(/[. ]+$/, '')

type Part = { text: string; tags: { key: string; optional: boolean; empty: boolean }[] }

/**
 * The folders of a template and its file name: / and \ both start a new one, also in the text of an optional tag. In a
 * tag they are "-". Without `valueOf` every tag has a value.
 */
function parts(template: string, valueOf: (tag: string) => string = () => 'x') {
  const all: Part[] = [{ text: '', tags: [] }]
  const add = (text: string) => {
    const [first, ...rest] = text.split(/[\\/]/)
    all[all.length - 1].text += first
    all.push(...rest.map((t) => ({ text: t, tags: [] })))
  }
  let at = 0
  for (const m of template.matchAll(tagInBraces)) {
    add(template.slice(at, m.index))
    at = m.index + m[0].length
    const value = valueOf(m[1].trim())
    const part = all[all.length - 1]
    part.tags.push({ key: keyOf(m[1].trim()), optional: m[2] !== undefined, empty: !value })
    part.text += value.replace(/[\\/]/g, '-')
    if (value) add(m[2] ?? '')
  }
  add(template.slice(at))
  return all
}

/** What is wrong with a template for file names, whatever the file. */
export function templateError(template: string) {
  const rest = template.replace(tagInBraces, '')
  if (rest.includes('{')) return 'A { has no }.'
  if (rest.includes('}')) return 'A } has no {.'
  if ([...template.matchAll(tagInBraces)].some((m) => !m[1].trim())) return 'A {} has no tag name.'
  return parts(template).slice(0, -1).some((p) => !p.tags.length && !clean(p.text)) ? 'The template gives no folder name.' : null
}

/**
 * A file's new name from its tags, its folder in the music folder (null: the template has none, or only ones whose
 * optional tags are empty), and the tags it needs that are empty or only dots: such a file keeps its name.
 */
export function formatName(template: string, f: TagFile) {
  const all = parts(template, (tag) => nameValue(f, tag))
  const last = all[all.length - 1]
  // Only dots: no name at all. A folder with only optional tags is then left out; a file needs a name
  const empty = new Set(all.flatMap((p) => {
    const nameless = !clean(p.text)
    return p.tags.filter((t) => (t.optional ? nameless && p === last : nameless || t.empty)).map((t) => t.key)
  }))
  const folders = all.slice(0, -1).map((p) => clean(p.text)).filter(Boolean)
  const stem = clean(last.text)
  return { folder: folders.length ? folders.join('/') : null, stem, name: stem + (/\.[^.]+$/.exec(baseName(f.path))?.[0] ?? ''), empty: [...empty] }
}

/** The first template that every one of these files has the tags for: the recent ones first, then the ready-made ones. */
export function bestRename(files: TagFile[]) {
  const all = [...patterns.recent, ...patterns.ready.map(([, p]) => p)].filter((p) => !templateError(p))
  return all.find((p) => files.every((f) => !formatName(p, f).empty.length)) ?? patterns.ready[0][1]
}

/** Names start numbers with a zero to sort well; the tag is the plain number: "01" is 1. "A1" stays. */
const withoutZeros = (name: string, v: string) =>
  ['track', 'tracktotal', 'disc', 'disctotal'].includes(keyOf(name)) && /^\d+$/.test(v) ? v.replace(/^0+(?=\d)/, '') : v

/** A year read from a name keeps the file's full date when it is the same year: 2021 never cuts "2021-05-14". */
function keepDate(f: TagFile, name: string, v: string) {
  const date = f.tags.date ?? ''
  return keyOf(name) === 'date' && /^\d{4}$/.test(v) && /\d{4}/.exec(date)?.[0] === v ? date : v
}

/** A template with folders: only for Tag to filename, as Fill from filename reads the file's name alone. */
export const hasFolder = (template: string) => parts(template).length > 1

/** Ready-made templates, and the user's own recent ones: empty until they use one (the server keeps those per user). `folders`: for Tag to filename only. */
export const patterns: { recent: string[]; ready: [string, string][]; folders: [string, string][] } = {
  recent: [],
  ready: [
    ['Number, artist, title', '{track} - {artist} - {title}'],
    ['Artist and title', '{artist} - {title}'],
    ['Number and title', '{track} - {title}'],
  ],
  folders: [['Album folder', '{albumartist}/{year} - {album}/{track} - {title}']],
}

/** The field's key for a tag as people write it: ALBUMARTIST is album_artist. */
export const keyOf = (name: string) => aliases[name.toLowerCase()] ?? name.toLowerCase()

/** The template that fits the most of these file names: the recent ones first, then the ready-made ones. */
export function bestPattern(files: TagFile[], cleanup: Cleanup = noCleanup) {
  const all = [...patterns.recent.filter((p) => !hasFolder(p)), ...patterns.ready.map(([, p]) => p)]
  const fits = (p: string) => files.filter((f) => readPattern(p, f, cleanup).values).length
  return all.reduce((best, p) => (fits(p) > fits(best) ? p : best), all[0])
}

/*
 * How Coral reads names, as the server's ArtistCredits.Parse does: the first pills, until the server answers. It uses
 * the indexer's own code and the admin's never-split names.
 */
export type Credit = { name: string; role: 'Main' | 'Guest' | 'Remixer' }
const separators = [',', '&', ';', ' x ', ' feat. ', ' ft. ']
const splitNames = (s: string) => separators.reduce((parts, sep) => parts.flatMap((p) => p.split(new RegExp(sep.replace('.', '\\.'), 'i'))), [s])
  .map((p) => p.trim()).filter(Boolean)
const remix = /\(([^()]*)(?: Edit| Remix| VIP| Bootleg)\)|\[([^[\]]*)(?: Edit| Remix| VIP| Bootleg)\]/i
const featTitle = /\((?:feat|ft|featuring)\.? (.*?)\)|\[(?:feat|ft|featuring)\.? (.*?)\]|(?:^|\s)(?:feat\.|ft\.|featuring) (.+?)(?=\s*[([]|$)/i
const featTag = /\s(?:feat\.|ft\.|featuring)\s/i

/** The credits from an artist tag: main artists, then guests after "feat.". */
export function artistCredits(artist: string): Credit[] {
  const m = featTag.exec(artist)
  const main = m ? artist.slice(0, m.index) : artist
  return [...splitNames(main).map((name) => ({ name, role: 'Main' as const })),
    ...(m ? splitNames(artist.slice(m.index + m[0].length)).map((name) => ({ name, role: 'Guest' as const })) : [])]
}

/** The credits from a title: guests after "feat.", then remixers. */
export function titleCredits(title: string): Credit[] {
  const f = featTitle.exec(title)
  const guests = f ? f[1] ?? f[2] ?? f[3] ?? '' : ''
  const r = remix.exec(title)
  const remixers = r ? r[1] ?? r[2] ?? '' : ''
  return [...splitNames(guests).map((name) => ({ name, role: 'Guest' as const })),
    ...splitNames(remixers).map((name) => ({ name, role: 'Remixer' as const }))]
}
