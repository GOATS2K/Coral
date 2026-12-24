import { describe, expect, test } from 'bun:test'
import { startInTracks } from '../../../src/clients/Coral.Web/src/remote/startIndex'
import type { PlaybackCommand } from '../../../src/clients/Coral.Web/src/remote/types'

/** A command as the server sends it on: `tracks` in trackIds order, without the missing ones. */
const command = (trackIds: string[], startIndex: number | null | undefined, missing: string[] = []) => ({
  trackIds, startIndex,
  tracks: trackIds.filter((id) => !missing.includes(id)).map((id) => ({ id })) as PlaybackCommand['tracks'],
})

describe('startInTracks', () => {
  const cases: { name: string; ids: string[]; start: number | null | undefined; missing?: string[]; expected: number }[] = [
    { name: 'nothing missing', ids: ['a', 'b', 'c'], start: 1, expected: 1 },
    { name: 'a missing track before the start', ids: ['a', 'b', 'c', 'd'], start: 2, missing: ['a'], expected: 1 },
    { name: 'a missing track before the last one', ids: ['a', 'b', 'c'], start: 2, missing: ['b'], expected: 1 },
    { name: 'the chosen track is missing: the first', ids: ['a', 'b', 'c', 'd'], start: 2, missing: ['c'], expected: 0 },
    { name: 'a missing track after the start', ids: ['a', 'b', 'c'], start: 1, missing: ['c'], expected: 1 },
    { name: 'the same track twice: the second copy', ids: ['a', 'b', 'a', 'c'], start: 2, expected: 2 },
    { name: 'the same track twice: the first copy', ids: ['b', 'a', 'c', 'a'], start: 1, expected: 1 },
    { name: 'the same track twice, and one missing between', ids: ['a', 'b', 'a', 'c'], start: 2, missing: ['b'], expected: 1 },
    { name: 'a missing track that is there twice', ids: ['x', 'a', 'x', 'b'], start: 3, missing: ['x'], expected: 1 },
    { name: 'past the end: the first', ids: ['a', 'b', 'c'], start: 3, expected: 0 },
    { name: 'below zero: the first', ids: ['a', 'b', 'c'], start: -1, expected: 0 },
    { name: 'no index: the first', ids: ['a', 'b', 'c'], start: undefined, expected: 0 },
    { name: 'a null index: the first', ids: ['a', 'b', 'c'], start: null, expected: 0 },
    { name: 'every track missing', ids: ['a', 'b'], start: 1, missing: ['a', 'b'], expected: 0 },
  ]
  for (const c of cases) {
    test(c.name, () => { expect(startInTracks(command(c.ids, c.start, c.missing))).toBe(c.expected) })
  }
})
