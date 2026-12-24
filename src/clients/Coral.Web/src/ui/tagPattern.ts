import { applyCase, hasCase, noCleanup, swapText, type Cleanup } from './tagCleanup'

/*
 * Templates with curly braces, as the server's TagTemplate reads them: {albumartist} - {album} ({year}) [{label}]/
 * {track} - {title}. Any tag by its name, / starts a folder, and everything else is text. The dialog draws its
 * previews with this while the user types; every save goes through the server, which runs the same rules
 * (tests/Content/tagging/templates.json is the cases both are tested on).
 */

/**
 * One file: its place in the music folder ("2020 - Album/01 - Title.flac") and its tags by Coral's key. From the
 * server also: its track, its state when read (stamp), whether Coral can write it, and other apps' data.
 */
export type TagFile = {
  path: string
  tags: Record<string, string>
  id?: string
  stamp?: string
  writable?: boolean
  appData?: { name: string; size: number }[]
  /** Tags the file stores more than one value for (several fields, or two names): key → how many. */
  counts?: Record<string, number>
}

/** One piece of a result: plain text, a value whose characters a name can't have were replaced, or an empty tag. */
export type Piece = { text: string; kind?: 'replaced' | 'empty'; tag?: string }
export type Formatted = { pieces: Piece[]; empty: string[]; replaced: boolean; error?: string }

/** Names people use for the fields a file stores under another key. */
const aliases: Record<string, string> = { albumartist: 'album_artist', year: 'date', tracknumber: 'track', discnumber: 'disc', key: 'initialkey' }

/** What may follow a tag after a colon: {title:upper}, {track:3}. */
const modifiers = ['upper', 'lower', 'caps']

/** What a file or folder name can't hold on Windows, macOS or Linux. Each becomes "-". */
const badChars = /[\\/:*?"<>|]/g

export const baseName = (p: string) => p.slice(p.search(/[\\/][^\\/]*$/) + 1)
export const folderOf = (p: string) => p.slice(0, Math.max(0, p.search(/[\\/][^\\/]*$/)))
const stem = (p: string) => baseName(p).replace(/\.[^.]+$/, '')

/**
 * A tag's value for a name: {format} is the file type in capitals, {track} has two digits unless a width is given.
 * {year} is the four digits of the year, also from a full date ("2021-05-14" gives 2021); {date} is the whole tag.
 */
function tagValue(f: TagFile, name: string, width?: number) {
  if (name === 'format') return (baseName(f.path).split('.').pop() ?? '').toUpperCase()
  if (name === 'year') return /\d{4}/.exec(f.tags.date ?? '')?.[0] ?? ''
  if (name === 'filename') return stem(f.path)
  const key = aliases[name] ?? name
  const v = f.tags[key] ?? ''
  if (key !== 'track' && key !== 'disc') return v
  const n = v.split('/')[0]
  return n ? n.padStart(width ?? (key === 'track' ? 2 : 1), '0') : ''
}

/** A file's new name from a pattern: the pieces to draw, the tags outside brackets that are empty (such a file can't be renamed), and an error for what Coral can't do. */
export function formatPattern(pattern: string, f: TagFile): Formatted {
  // "\\" starts a folder too, on every system
  pattern = pattern.replaceAll('\\', '/')
  const empty: string[] = []
  const state = { replaced: false }
  const out: Piece[] = []
  // A (…) or […] group with tags in it: when all of its tags are empty, it goes with the space before it.
  const groups = /[[(][^[\]()]*\{[^{}]*\}[^[\]()]*[\])]/g
  let last = 0
  for (const g of pattern.matchAll(groups)) {
    const plain = formatPlain(pattern.slice(last, g.index), f, empty, state)
    if (typeof plain === 'string') return { pieces: [], empty, replaced: state.replaced, error: plain }
    out.push(...plain)
    // What stands in brackets may be missing: its empty tags aren't reported.
    const inner = formatPlain(g[0].slice(1, -1), f, [], state)
    if (typeof inner === 'string') return { pieces: [], empty, replaced: state.replaced, error: inner }
    if (inner.some((p) => p.kind === 'empty') && inner.every((p) => p.kind === 'empty' || !p.text.trim())) {
      const prev = out.at(-1)
      if (prev) prev.text = prev.text.replace(/ $/, '')
    } else {
      // Spaces left by an empty tag go: "[{label} {format}]" without a label is "[FLAC]".
      const kept = inner.filter((p, i) => p.kind !== 'empty' && !(!p.text.trim() && (inner[i - 1]?.kind === 'empty' || inner[i + 1]?.kind === 'empty' || i === 0 || i === inner.length - 1)))
      out.push({ text: g[0][0] }, ...kept, { text: g[0].at(-1)! })
    }
    last = g.index + g[0].length
  }
  const rest = formatPlain(pattern.slice(last), f, empty, state)
  if (typeof rest === 'string') return { pieces: [], empty, replaced: state.replaced, error: rest }
  return { pieces: [...out, ...rest], empty, replaced: state.replaced }
}

/** Text and {tags}, without groups. Returns an error line for a pattern Coral can't use. */
function formatPlain(pattern: string, f: TagFile, empty: string[], state: { replaced: boolean }): Piece[] | string {
  const pieces: Piece[] = []
  for (const m of pattern.matchAll(/\{\{|\}\}|\{([^{}]*)\}|[{}]|[^{}]+/g)) {
    const t = m[0]
    if (t === '{{' || t === '}}') { pieces.push({ text: t[0] }); continue }
    if (t === '{') return 'A { has no }.'
    if (t === '}') return 'A } has no {.'
    if (m[1] === undefined) { pieces.push({ text: t }); continue }
    const [name, mod] = m[1].split(':').map((x) => x.trim().toLowerCase())
    if (!name) return 'A {} has no tag name.'
    const width = mod && /^\d+$/.test(mod) ? Number(mod) : undefined
    if (mod && width === undefined && !modifiers.includes(mod)) return `Coral does not know {${m[1]}}.`
    let v = tagValue(f, name, width)
    if (!v) { if (!empty.includes(name.toUpperCase())) empty.push(name.toUpperCase()); pieces.push({ text: '', kind: 'empty', tag: name.toUpperCase() }); continue }
    if (mod === 'upper') v = v.toUpperCase()
    else if (mod === 'lower') v = v.toLowerCase()
    else if (mod === 'caps') v = v.toLowerCase().replace(/(^|\s)\S/g, (c) => c.toUpperCase())
    const clean = v.replace(badChars, '-')
    if (clean !== v) state.replaced = true
    pieces.push({ text: clean, kind: clean === v ? undefined : 'replaced' })
  }
  return pieces
}

/** Tags from a file name: the pattern's {tags} are the parts between its text. Values are null when the name doesn't fit. */
export function readPattern(pattern: string, f: TagFile, cleanup: Cleanup = noCleanup): { names: string[]; values: string[] | null } {
  const names: string[] = []
  const rx = pattern.split(/(\{[^{}]+\})/).map((part) => {
    if (/^\{[^{}]+\}$/.test(part)) { names.push(part.slice(1, -1).toUpperCase()); return '(.+?)' }
    return part.replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  }).join('')
  const m = new RegExp(`^${rx}$`).exec(swapText(stem(f.path), cleanup.swaps))
  return { names, values: m ? m.slice(1).map((v, i) => keepDate(f, names[i], hasCase(keyOf(names[i])) ? applyCase(v.trim(), cleanup.case) : v.trim())) : null }
}

/** A year read from a name keeps the file's full date when it is the same year: 2021 never cuts "2021-05-14". */
function keepDate(f: TagFile, name: string, v: string) {
  const date = f.tags.date ?? ''
  return keyOf(name) === 'date' && /^\d{4}$/.test(v) && /\d{4}/.exec(date)?.[0] === v ? date : v
}

/** Ready-made templates, and the user's own recent ones: empty until they use one (the server keeps those per user). */
export const patterns: Record<'rename' | 'names', { recent: string[]; ready: [string, string][] }> = {
  rename: {
    recent: [],
    ready: [
      ['Number, artist, title', '{track} - {artist} - {title}'],
      ['Artist and title', '{artist} - {title}'],
      ['Number and title', '{track} - {title}'],
      ['Album folder, numbered', '{albumartist} - {album} ({year})/{track} - {title}'],
    ],
  },
  names: {
    recent: [],
    ready: [
      ['Number, artist, title', '{track} - {artist} - {title}'],
      ['Artist and title', '{artist} - {title}'],
      ['Number and title', '{track} - {title}'],
    ],
  },
}

/** The first template that every one of these files has the tags for. */
export function bestRename(files: TagFile[]) {
  const all = [...patterns.rename.recent, ...patterns.rename.ready.map(([, p]) => p)]
  return all.find((p) => files.every((f) => !formatPattern(p, f).empty.length)) ?? '{title}'
}

/** The field's key for a tag as people write it: ALBUMARTIST is album_artist. */
export const keyOf = (name: string) => aliases[name.toLowerCase()] ?? name.toLowerCase()

/** The template that fits the most of these file names: the recent ones first, then the ready-made ones. */
export function bestPattern(files: TagFile[]) {
  const all = [...patterns.names.recent, ...patterns.names.ready.map(([, p]) => p)]
  const fits = (p: string) => files.filter((f) => readPattern(p, f).values).length
  return all.reduce((best, p) => (fits(p) > fits(best) ? p : best), all[0])
}

/*
 * How Coral reads names, as the server's ArtistCredits.Parse will after task 463 (a stand-in for the design: the
 * dialog asks the server, which uses the indexer's own code and the admin's never-split names).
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

/** "Main: Artist A · Guest: Artist B": each role once, its names joined. */
export function creditLine(credits: Credit[]) {
  const roles = (['Main', 'Guest', 'Remixer'] as const).filter((role) => credits.some((c) => c.role === role))
  return roles.map((role) => `${role}: ${credits.filter((c) => c.role === role).map((c) => c.name).join(', ')}`).join(' · ')
}
