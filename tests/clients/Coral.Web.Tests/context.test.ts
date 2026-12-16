import { describe, expect, test } from 'bun:test'
import { contextDto, fromContextDto } from '../../../src/clients/Coral.Web/src/remote/context'
import type { PlaybackContext } from '../../../src/clients/Coral.Web/src/state/atoms'
import type { PlaybackContextDto } from '../../../src/clients/Coral.Web/src/remote/types'

const id = '3f2b8c4e-1a2b-4c3d-8e9f-0a1b2c3d4e5f'
const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i

/** Every context the app plays from, what it sends, and what comes back (null: no context). */
const cases: { app: PlaybackContext; hub: PlaybackContextDto; back: PlaybackContext | null }[] = [
  { app: { kind: 'album', id }, hub: { kind: 'Album', id }, back: { kind: 'album', id } },
  { app: { kind: 'playlist', id }, hub: { kind: 'Playlist', id }, back: { kind: 'playlist', id } },
  { app: { kind: 'artist', id }, hub: { kind: 'Artist', id }, back: { kind: 'artist', id } },
  { app: { kind: 'discography', id }, hub: { kind: 'Discography', id }, back: { kind: 'discography', id } },
  { app: { kind: 'search', id: 'break' }, hub: { kind: 'Search', id: null, name: 'break' }, back: { kind: 'search', id: 'break' } },
  { app: { kind: 'favourites', id: 'favourites' }, hub: { kind: 'Favorites', id: null }, back: { kind: 'favourites', id: 'favourites' } },
  { app: { kind: 'tracks', id: 'tracks' }, hub: { kind: 'Tracks', id: null }, back: { kind: 'tracks', id: 'tracks' } },
  { app: { kind: 'radio', id, name: 'Song' }, hub: { kind: 'Other', id }, back: null },
]

describe('contextDto', () => {
  for (const c of cases) {
    test(`${c.app.kind} goes as ${c.hub.kind}`, () => {
      expect(contextDto(c.app)).toEqual(c.hub)
    })
    test(`${c.app.kind}: the id is a GUID or null`, () => {
      const dto = contextDto(c.app)
      expect(dto?.id == null || guid.test(dto.id)).toBe(true)
    })
  }

  test('no context', () => {
    expect(contextDto(null)).toBeNull()
  })

  test('an id that is not a GUID goes as null', () => {
    expect(contextDto({ kind: 'album', id: 'break' })).toEqual({ kind: 'Album', id: null })
  })
})

describe('fromContextDto', () => {
  for (const c of cases) {
    test(`${c.hub.kind} comes back as ${c.back?.kind ?? 'no context'}`, () => {
      expect(fromContextDto(c.hub)).toEqual(c.back)
    })
  }

  test('what Desktop sends for an artist and a source', () => {
    expect(fromContextDto({ kind: 'Artist', id, name: 'Band' })).toEqual({ kind: 'artist', id })
    expect(fromContextDto({ kind: 'Other', id: null, name: 'Recommended' })).toBeNull()
  })

  test('a search with no text, a kind with no id, None and nothing are no context', () => {
    expect(fromContextDto({ kind: 'Search', id: null, name: null })).toBeNull()
    expect(fromContextDto({ kind: 'Album', id: null })).toBeNull()
    expect(fromContextDto({ kind: 'None' })).toBeNull()
    expect(fromContextDto(null)).toBeNull()
    expect(fromContextDto(undefined)).toBeNull()
  })
})
