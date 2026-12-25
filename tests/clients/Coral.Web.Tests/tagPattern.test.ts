import { describe, expect, test } from 'bun:test'
import cases from '../../Content/tagging/templates.json'
import { readPattern, type TagFile } from '../../../src/clients/Coral.Web/src/ui/tagPattern'
import { applyCase, type Case } from '../../../src/clients/Coral.Web/src/ui/tagCleanup'

// The cases the server's TagTemplate is tested against too (TagTemplateTests): the live preview and the save agree.
const file = (c: { file: string; tags: Record<string, string> }): TagFile => ({ path: `Music/Album/${c.file}`, tags: c.tags })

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
