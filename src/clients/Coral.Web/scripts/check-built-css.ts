/**
 * Checks that the production build keeps every blur the source sets (run `bun run build` first, CI does both).
 *
 *   bun run check-css                          # src/index.css against dist/assets/*.css
 *   bun scripts/check-built-css.ts <source.css> <built.css>
 *
 * Vite's CSS minifier (lightningcss 1.33) merges `backdrop-filter` and `-webkit-backdrop-filter` in one rule into
 * the one written last. With the prefixed one last, the build has only `-webkit-backdrop-filter`, which Chrome and
 * Edge ignore, so menus, the player bar and toasts lose their blur. Written alone, `backdrop-filter` comes out as
 * both: the standard one for Chrome, Edge, Firefox and Safari 18, the prefixed one for Safari 16.4 to 17.
 *
 * So the source writes `backdrop-filter` only, and every source rule with a blur must have both names in the build.
 */
import { readdirSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { fileURLToPath } from 'node:url'

interface Rule {
  /** The enclosing at-rules, outermost first, e.g. "@media (max-width: 700px)". */
  context: string[]
  selectors: string[]
  /** Property name (lower case) → value, the last one written wins. */
  decls: Map<string, string>
}

/** Splits CSS into style rules. Enough for Coral's own CSS and lightningcss's output: comments, strings, nesting. */
function parseRules(css: string): Rule[] {
  const rules: Rule[] = []
  const stack: string[] = []
  let buf = ''
  let i = 0
  while (i < css.length) {
    const ch = css[i]
    if (ch === '/' && css[i + 1] === '*') {
      const end = css.indexOf('*/', i + 2)
      i = end < 0 ? css.length : end + 2
      continue
    }
    if (ch === '"' || ch === "'") {
      let j = i + 1
      while (j < css.length && css[j] !== ch) j += css[j] === '\\' ? 2 : 1
      buf += css.slice(i, j + 1)
      i = j + 1
      continue
    }
    if (ch === '{') {
      stack.push(buf.trim())
      buf = ''
    } else if (ch === '}') {
      const prelude = stack.pop() ?? ''
      if (!prelude.startsWith('@')) {
        const decls = new Map<string, string>()
        for (const decl of splitTop(buf, ';')) {
          const colon = decl.indexOf(':')
          if (colon > 0) decls.set(decl.slice(0, colon).trim().toLowerCase(), decl.slice(colon + 1).trim())
        }
        rules.push({ context: stack.filter(s => s.startsWith('@')), selectors: splitTop(prelude, ','), decls })
      }
      buf = ''
    } else if (ch === ';' && stack.length === 0) {
      buf = '' // a top-level statement such as @import
    } else {
      buf += ch
    }
    i++
  }
  return rules
}

/** Splits on a separator outside brackets and parentheses, dropping empty parts. */
function splitTop(text: string, sep: string): string[] {
  const parts: string[] = []
  let depth = 0
  let part = ''
  for (const ch of text) {
    if (ch === '(' || ch === '[') depth++
    else if (ch === ')' || ch === ']') depth--
    if (ch === sep && depth === 0) {
      parts.push(part.trim())
      part = ''
    } else part += ch
  }
  parts.push(part.trim())
  return parts.filter(Boolean)
}

/** The same selector before and after minifying: no spaces, no quotes. */
const normalize = (selector: string) => selector.replace(/\s+/g, '').replace(/["']/g, '')

const blurOf = (rule: Rule) => rule.decls.get('backdrop-filter') ?? rule.decls.get('-webkit-backdrop-filter')

function check(source: string, built: string): { checked: number; errors: string[] } {
  const builtBySelector = new Map<string, Rule[]>()
  for (const rule of parseRules(built)) {
    for (const s of rule.selectors) {
      const key = normalize(s)
      builtBySelector.set(key, [...(builtBySelector.get(key) ?? []), rule])
    }
  }
  const errors: string[] = []
  let checked = 0
  for (const rule of parseRules(source)) {
    if (!blurOf(rule)) continue
    const name = [...rule.context, rule.selectors.join(', ')].join(' ')
    if (rule.decls.has('-webkit-backdrop-filter')) {
      errors.push(`Write backdrop-filter only. The build adds -webkit-backdrop-filter: ${name}`)
    }
    for (const selector of rule.selectors) {
      checked++
      // The same selector in the same number of at-rules, so a phone-only rule is matched with its phone-only copy.
      const candidates = (builtBySelector.get(normalize(selector)) ?? []).filter(r => r.context.length === rule.context.length)
      if (candidates.length === 0) {
        errors.push(`No built rule for ${[...rule.context, selector].join(' ')}`)
        continue
      }
      const kept = candidates.some(r => r.decls.has('backdrop-filter') && r.decls.has('-webkit-backdrop-filter'))
      if (!kept) {
        const seen = candidates.map(r => [...r.decls].filter(([p]) => p.includes('backdrop-filter')).map(([p, v]) => `${p}:${v}`).join(';') || 'nothing')
        errors.push(`No blur in the build: ${[...rule.context, selector].join(' ')}. Built: ${seen.join(' | ')}`)
      }
    }
  }
  return { checked, errors }
}

const root = fileURLToPath(new URL('..', import.meta.url))
let [sourcePath, builtPath] = process.argv.slice(2)
sourcePath ??= join(root, 'src/index.css')
if (!builtPath) {
  const assets = join(root, 'dist/assets')
  let files: string[] = []
  try {
    files = readdirSync(assets).filter(f => f.endsWith('.css'))
  } catch {
    // no build yet
  }
  if (files.length !== 1) {
    console.error(`Expected one CSS file in ${assets}, found ${files.length}. Run bun run build first.`)
    process.exit(1)
  }
  builtPath = join(assets, files[0])
}
const { checked, errors } = check(readFileSync(sourcePath, 'utf8'), readFileSync(builtPath, 'utf8'))
if (checked === 0) errors.push(`No rule with a blur in ${sourcePath}.`)
for (const e of errors) console.error(e)
if (errors.length) process.exit(1)
console.info(`Built CSS keeps the blur in ${checked} rules.`)
