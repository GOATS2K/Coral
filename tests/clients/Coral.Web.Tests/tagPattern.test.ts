import { describe, expect, test } from 'bun:test'
import cases from '../../Content/tagging/templates.json'
import { formatName, readPattern, templateError, type TagFile } from '../../../src/clients/Coral.Web/src/ui/tagPattern'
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

describe('tag to filename', () => {
  for (const c of cases.write) {
    test(`${c.template} for ${JSON.stringify(c.tags)}`, () => {
      const out = formatName(c.template, file(c as unknown as { file: string; tags: Record<string, string> }))
      expect(out.empty).toEqual(c.empty)
      if (c.name) expect(out).toMatchObject({ name: c.name, folder: 'folder' in c ? c.folder : null })
    })
  }

  test('says what is wrong with a template', () => {
    expect(templateError('{track} - {title}')).toBeNull()
    expect(templateError('{album}/{title}')).toBeNull()
    for (const template of ['{album}//{title}', '/{title}', '..\\{title}']) expect(templateError(template)).toBe('The template gives no folder name.')
    expect(templateError('{track')).toBe('A { has no }.')
    expect(templateError('track}')).toBe('A } has no {.')
    for (const template of ['{} {title}', '{? - }{title}']) expect(templateError(template)).toBe('A {} has no tag name.')
    expect(templateError('{album?/}{title}')).toBeNull()
  })
})

describe('casing', () => {
  for (const c of cases.case) {
    test(`${c.case}: ${c.text}`, () => expect(applyCase(c.text, c.case as Case)).toBe(c.out))
  }
})
