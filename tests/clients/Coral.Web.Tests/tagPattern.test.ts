import { describe, expect, test } from 'bun:test'
import cases from '../../Content/tagging/templates.json'
import { formatPattern, readPattern, type TagFile } from '../../../src/clients/Coral.Web/src/ui/tagPattern'
import { applyCase, type Case } from '../../../src/clients/Coral.Web/src/ui/tagCleanup'

// The cases the server's TagTemplate is tested against too (TagTemplateTests): the live preview and the save agree.
const file = (c: { file: string; tags: Record<string, string> }): TagFile => ({ path: `Music/Album/${c.file}`, tags: c.tags })

describe('tag to filename', () => {
  for (const c of cases.format) {
    test(c.template, () => {
      const out = formatPattern(c.template, file(c))
      if ('error' in c) {
        expect(out.error).toBe(c.error)
        return
      }
      expect(out.error).toBeUndefined()
      expect(out.pieces.map((p) => p.text).join('')).toBe(c.text!)
      expect(out.empty).toEqual(c.empty!)
      expect(out.replaced).toBe('replaced' in c ? c.replaced! : false)
    })
  }
})

describe('filename to tag', () => {
  for (const c of cases.read) {
    test(`${c.template} on ${c.file}`, () => {
      const cleanup = { swaps: 'swaps' in c ? c.swaps! : [], case: ('case' in c ? c.case : 'keep') as Case }
      const out = readPattern(c.template, file(c), cleanup)
      expect(out.names).toEqual(c.names)
      expect(out.values).toEqual(c.values)
    })
  }
})

describe('casing', () => {
  for (const c of cases.case) {
    test(`${c.case}: ${c.text}`, () => expect(applyCase(c.text, c.case as Case)).toBe(c.out))
  }
})
