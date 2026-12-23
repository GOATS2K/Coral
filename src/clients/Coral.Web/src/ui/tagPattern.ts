/*
 * DESIGN ONLY (task 463): a stand-in for the server's pattern engine, so the tag editor's design shows real results.
 * Mp3tag's language: %tag%, 'text', $function(…), and \ for a folder. The server owns the real one.
 */

/** One file: its place in the music folder ("2018 - Travel Light/01 - ….m4a") and its tags, keyed as the file stores them. */
export type TagFile = { path: string; tags: Record<string, string> }

/** One piece of a result: plain text, a value whose characters a name can't have were replaced, or an empty tag. */
export type Piece = { text: string; kind?: 'replaced' | 'empty'; tag?: string }
export type Formatted = { pieces: Piece[]; empty: string[]; replaced: boolean; error?: string }

/** Mp3tag's names for the fields a file stores under another key. */
const aliases: Record<string, string> = { albumartist: 'album_artist', year: 'date', tracknumber: 'track', discnumber: 'disc' }

/** The functions of the first version. */
export const functions = ['upper', 'lower', 'caps', 'num', 'left', 'right', 'replace', 'trim', 'if', 'if2']

/** What a file or folder name can't hold on Windows, macOS or Linux. Each becomes "-". */
const badChars = /[\\/:*?"<>|]/g

export const baseName = (p: string) => p.slice(p.lastIndexOf('/') + 1)
export const folderOf = (p: string) => p.slice(0, Math.max(0, p.lastIndexOf('/')))
const stem = (p: string) => baseName(p).replace(/\.[^.]+$/, '')

function tagValue(f: TagFile, name: string) {
  const n = name.toLowerCase()
  if (n === '_extension') return baseName(f.path).split('.').pop() ?? ''
  if (n === '_filename') return stem(f.path)
  const key = aliases[n] ?? n
  const v = f.tags[key] ?? ''
  return key === 'track' || key === 'disc' ? v.split('/')[0] : v
}

const join = (ps: Piece[] | undefined) => (ps ?? []).map((p) => p.text).join('')

function call(name: string, args: Piece[][]) {
  const a = join(args[0])
  const n = Number(join(args[1]))
  switch (name) {
    case 'upper': return a.toUpperCase()
    case 'lower': return a.toLowerCase()
    case 'caps': return a.toLowerCase().replace(/(^|\s)\S/g, (m) => m.toUpperCase())
    case 'num': return a ? a.padStart(n, '0') : ''
    case 'left': return a.slice(0, n)
    case 'right': return a.slice(-n)
    case 'replace': return a.split(join(args[1])).join(join(args[2]))
    case 'trim': return a.trim()
    case 'if': return a ? join(args[1]) : join(args[2])
    default: return a || join(args[1])
  }
}

/** A file's new name from a pattern: the pieces to draw, the tags that were empty, and an error for what Coral can't do. */
export function formatPattern(pattern: string, f: TagFile): Formatted {
  const empty: string[] = []
  let replaced = false
  let i = 0
  const read = (stops: string): Piece[] | string => {
    const out: Piece[] = []
    while (i < pattern.length && !stops.includes(pattern[i])) {
      const c = pattern[i]
      if (c === "'") {
        const end = pattern.indexOf("'", i + 1)
        if (end < 0) return 'A quote has no end.'
        out.push({ text: end === i + 1 ? "'" : pattern.slice(i + 1, end) })
        i = end + 1
      } else if (c === '%') {
        const end = pattern.indexOf('%', i + 1)
        if (end < 0) return 'A % has no end.'
        const name = pattern.slice(i + 1, end)
        i = end + 1
        const raw = tagValue(f, name)
        if (!raw) {
          empty.push(name.toUpperCase())
          out.push({ text: '', kind: 'empty', tag: name.toUpperCase() })
          continue
        }
        const clean = raw.replace(badChars, '-')
        if (clean !== raw) replaced = true
        out.push({ text: clean, kind: clean === raw ? undefined : 'replaced' })
      } else if (c === '$') {
        const open = pattern.indexOf('(', i)
        const name = open < 0 ? '' : pattern.slice(i + 1, open)
        if (!/^[a-z0-9_]+$/i.test(name)) return 'A function needs a name and ( ).'
        if (!functions.includes(name.toLowerCase())) return `Coral can’t use $${name}.`
        i = open + 1
        const args: Piece[][] = []
        for (;;) {
          const arg = read(',)')
          if (typeof arg === 'string') return arg
          args.push(arg)
          if (pattern[i] === ',') { i++; continue }
          if (pattern[i] === ')') { i++; break }
          return `$${name} has no ).`
        }
        out.push({ text: call(name.toLowerCase(), args), kind: args.flat().some((p) => p.kind === 'replaced') ? 'replaced' : undefined })
      } else {
        out.push({ text: c === '\\' ? '/' : c })
        i++
      }
    }
    return out
  }
  const pieces = read('')
  if (typeof pieces === 'string') return { pieces: [], empty, replaced, error: pieces }
  return { pieces, empty, replaced }
}

/** Tags from a file name: the pattern's %tags% are the parts between its text. Values are null when the name doesn't fit. */
export function readPattern(pattern: string, f: TagFile): { names: string[]; values: string[] | null } {
  const names: string[] = []
  const rx = pattern.split(/(%[^%]+%)/).map((part) => {
    if (/^%[^%]+%$/.test(part)) { names.push(part.slice(1, -1).toUpperCase()); return '(.+?)' }
    return part.replace(/'/g, '').replace(/[.*+?^${}()|[\]\\]/g, '\\$&')
  }).join('')
  const m = new RegExp(`^${rx}$`).exec(stem(f.path))
  return { names, values: m ? m.slice(1).map((v) => v.trim()) : null }
}

/** Ready-made patterns, and the user's recent ones (the server keeps those per user). */
export const patterns = {
  rename: {
    recent: ["%ALBUMARTIST% - %ALBUM% (%YEAR%) '['%CATALOGNUMBER%']' '['WEB $upper(%_extension%)']'\\$num(%track%, 2) - %artist% - %title%"],
    ready: [
      ['Album folder, numbered', '%albumartist% - %album% (%year%)\\$num(%track%,2) - %title%'],
      ['Number, artist, title', '$num(%track%,2) - %artist% - %title%'],
      ['Number and title', '$num(%track%,2) - %title%'],
    ],
  },
  names: {
    recent: ['%artist% - %title% [%edition%]'],
    ready: [
      ['Number, artist, title', '%track% - %artist% - %title%'],
      ['Artist and title', '%artist% - %title%'],
      ['Number and title', '%track% - %title%'],
    ],
  },
}
